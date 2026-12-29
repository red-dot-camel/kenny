using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Pgvector;

namespace Kenny.Core.Documents;

/// <summary>Rebuilds one visible document's embedding sources outside the scan and review critical path.</summary>
public sealed partial class DocumentEmbeddingIndex(
    IDbContextFactory<KennyDb> databases,
    AiTaskEmbeddings embeddings,
    TimeProvider time,
    ILogger<DocumentEmbeddingIndex>? logger = null)
{
    const int RequestCharacterLimit = 16_000;
    // PostgreSQL's default whitespace set differs from string.IsNullOrWhiteSpace.
    static readonly char[] s_whitespace = Enumerable.Range(char.MinValue, char.MaxValue + 1)
        .Select(value => (char)value).Where(char.IsWhiteSpace).ToArray();

    /// <summary>Replaces all vectors for a visible document, or leaves existing vectors untouched on failure.</summary>
    public async Task<int> IndexAsync(Guid documentId, SignedInUser? caller, CancellationToken cancellationToken)
    {
        if (documentId == Guid.Empty)
            throw new ArgumentException("The document ID is empty.", nameof(documentId));
        if (caller is null || !embeddings.Enabled)
            return 0;
        var result = await IndexAsync(documentId, db => DocumentReader.VisibleTo(db, caller), cancellationToken).ConfigureAwait(false);
        return result.Count;
    }

    /// <summary>Indexes a document outside the trash for the background warmer, which acts for no account.</summary>
    internal Task<(int Count, EmbeddingFailure? Failure)> IndexAsync(Guid documentId, CancellationToken cancellationToken) =>
        embeddings.Enabled
            ? IndexAsync(documentId, db => db.Documents.Where(d => d.TrashedAt == null), cancellationToken)
            : Task.FromResult<(int, EmbeddingFailure?)>((0, EmbeddingFailure.Unavailable));

    /// <summary>
    /// Returns documents outside the trash whose current-model vectors are missing or older than the metadata revision,
    /// so the warmer also covers new filings, imports, corrections and a changed model.
    /// </summary>
    public Task<IReadOnlyList<Guid>> PendingAsync(int limit, CancellationToken cancellationToken) =>
        PendingAsync(limit, [], null, cancellationToken);

    /// <summary>How many documents outside the trash are fully indexed for the current model, and how many there are.</summary>
    public async Task<(int Indexed, int Total)> ProgressAsync(CancellationToken cancellationToken)
    {
        if (!embeddings.Enabled)
            return (0, 0);
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var total = await db.Documents.CountAsync(d => d.TrashedAt == null, cancellationToken).ConfigureAwait(false);
        var pending = await Pending(db, embeddings.Model).CountAsync(cancellationToken).ConfigureAwait(false);
        return (total - pending, total);
    }

    static IQueryable<Document> Pending(KennyDb db, string model) =>
        db.Documents.AsNoTracking()
            .Where(d => d.TrashedAt == null
                && (!db.DocumentEmbeddings.Any(e => e.DocumentId == d.Id && e.Model == model
                        && e.PageId == null && e.DocumentRevision == d.Revision)
                    || d.Pages.SelectMany(p => p.Texts).Count(t => t.Text.Trim(s_whitespace) != "")
                        != db.DocumentEmbeddings.Count(e => e.DocumentId == d.Id && e.Model == model && e.PageId != null)
                    || d.Pages.SelectMany(p => p.Texts).Any(t => t.Text.Trim(s_whitespace) != ""
                        && !db.DocumentChunks.Any(c => c.PageId == t.PageId && c.Engine == t.Engine
                            && c.Model == model && c.DocumentRevision == d.Revision))));

    internal async Task<IReadOnlyList<Guid>> PendingAsync(
        int limit, Guid[] deferred, Guid? after, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        if (!embeddings.Enabled)
            return [];
        var model = embeddings.Model;
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var pending = Pending(db, model);
        if (deferred.Length > 0)
            pending = pending.Where(d => !deferred.Contains(d.Id));
        if (after is Guid cursor)
            pending = pending.Where(d => d.Id.CompareTo(cursor) > 0);
        return await pending
            .OrderBy(d => d.Id).Select(d => d.Id).Take(limit)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    async Task<(int Count, EmbeddingFailure? Failure)> IndexAsync(
        Guid documentId, Func<KennyDb, IQueryable<Document>> scope, CancellationToken cancellationToken)
    {
        if (documentId == Guid.Empty)
            throw new ArgumentException("The document ID is empty.", nameof(documentId));

        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var document = await scope(db).AsNoTracking()
            .Include(d => d.Pages).ThenInclude(p => p.Texts)
            .SingleOrDefaultAsync(d => d.Id == documentId, cancellationToken).ConfigureAwait(false);
        if (document is null)
            return (0, null);

        var sources = new List<Source>
        {
            new("metadata", null, null, document.Title + "\n" + document.Summary),
        };
        sources.AddRange(document.Pages.SelectMany(page => page.Texts
            .Where(text => !string.IsNullOrWhiteSpace(text.Text))
            .Select(text => new Source($"page/{page.Id:N}/{text.Engine}", page.Id, text.Engine, text.Text))));
        var pageSourceCount = sources.Count;
        var prefix = ChunkPrefix(document);
        var chunks = new List<(Source Source, int Index, PageChunker.Chunk Range)>();
        foreach (var page in document.Pages)
            foreach (var text in page.Texts.Where(text => !string.IsNullOrWhiteSpace(text.Text)))
            {
                var ranges = PageChunker.Split(text.Text);
                for (var i = 0; i < ranges.Count; i++)
                {
                    var range = ranges[i];
                    chunks.Add((new($"chunk/{page.Id:N}/{text.Engine}/{i}", page.Id, text.Engine,
                        string.Concat(prefix, text.Text.AsSpan(range.Start, range.Length))), i, range));
                }
            }
        sources.AddRange(chunks.Select(chunk => chunk.Source));
        var model = embeddings.Model;
        var vectors = new List<ReadOnlyMemory<float>>(sources.Count);
        var taskSource = AiTaskSource.ForDocument(document.Id);
        foreach (var batch in Batches(document.Id, sources))
        {
            var result = await embeddings.GenerateAsync(batch, taskSource, cancellationToken).ConfigureAwait(false);
            if (result.Failure is not null)
            {
                var stillVisible = await scope(db).AnyAsync(d => d.Id == documentId, cancellationToken).ConfigureAwait(false);
                return (0, stillVisible ? result.Failure : null);
            }
            vectors.AddRange(result.Vectors);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        // Do not write vectors for a document trashed, removed or revised while the provider was working.
        var current = await db.Documents.FromSql(
                $"SELECT * FROM documents WHERE id = {documentId} AND trashed_at IS NULL AND revision = {document.Revision} FOR UPDATE")
            .AnyAsync(cancellationToken).ConfigureAwait(false);
        if (!current)
            return (0, null);
        await db.DocumentEmbeddings.Where(e => e.DocumentId == documentId && e.Model == model)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        await db.DocumentChunks.Where(c => c.DocumentId == documentId && c.Model == model)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        for (var index = 0; index < pageSourceCount; index++)
        {
            var source = sources[index];
            db.DocumentEmbeddings.Add(new DocumentEmbedding
            {
                DocumentId = documentId,
                PageId = source.PageId,
                Engine = source.Engine,
                SourceId = source.Id,
                Model = model,
                DocumentRevision = document.Revision,
                Vector = new Vector(vectors[index].ToArray()),
                IndexedAt = now,
            });
        }
        for (var index = 0; index < chunks.Count; index++)
        {
            var (source, chunkIndex, range) = chunks[index];
            db.DocumentChunks.Add(new DocumentChunk
            {
                DocumentId = documentId,
                PageId = source.PageId!.Value,
                Engine = source.Engine!,
                ChunkIndex = chunkIndex,
                Start = range.Start,
                Length = range.Length,
                Model = model,
                DocumentRevision = document.Revision,
                Vector = new Vector(vectors[pageSourceCount + index].ToArray()),
                IndexedAt = now,
            });
        }
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return (pageSourceCount, null);
    }

    // Each passage is embedded with its document's title and date so that a question can match on either.
    internal static string ChunkPrefix(Document document) =>
        document.DocumentDate is { } date ? $"{document.Title} ({date:yyyy-MM-dd})\n" : document.Title + "\n";

    IEnumerable<List<string>> Batches(Guid documentId, IEnumerable<Source> sources)
    {
        var batch = new List<string>();
        var length = 0;
        foreach (var source in sources)
        {
            var text = source.Text;
            if (text.Length > RequestCharacterLimit)
            {
                var cut = char.IsSurrogatePair(text, RequestCharacterLimit - 1)
                    ? RequestCharacterLimit - 1 : RequestCharacterLimit;
                LogSourceCut(logger ?? NullLogger<DocumentEmbeddingIndex>.Instance, documentId, text.Length, cut);
                text = text[..cut];
            }
            if (length + text.Length > RequestCharacterLimit)
            {
                yield return batch;
                batch = [];
                length = 0;
            }
            batch.Add(text);
            length += text.Length;
        }
        if (batch.Count > 0)
            yield return batch;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Document {DocumentId}: embedding source cut from {OriginalCount} to {SentCount} characters")]
    static partial void LogSourceCut(ILogger logger, Guid documentId, int originalCount, int sentCount);

    sealed record Source(string Id, Guid? PageId, string? Engine, string Text);
}
