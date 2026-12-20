using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Data;
using Microsoft.EntityFrameworkCore;
using Pgvector;

namespace Kenny.Core.Documents;

/// <summary>Rebuilds one visible document's embedding sources outside the scan and review critical path.</summary>
public sealed class DocumentEmbeddingIndex(
    IDbContextFactory<KennyDb> databases,
    AiTaskEmbeddings embeddings,
    TimeProvider time)
{
    /// <summary>Indexes title/summary and each page-text engine, or leaves existing vectors untouched when generation is unavailable.</summary>
    public async Task<int> IndexAsync(Guid documentId, SignedInUser? caller, CancellationToken cancellationToken)
    {
        if (documentId == Guid.Empty)
            throw new ArgumentException("The document ID is empty.", nameof(documentId));
        if (caller is null)
            return 0;

        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var document = await DocumentReader.VisibleTo(db, caller).AsNoTracking()
            .Include(d => d.Pages).ThenInclude(p => p.Texts)
            .SingleOrDefaultAsync(d => d.Id == documentId, cancellationToken).ConfigureAwait(false);
        if (document is null)
            return 0;

        var sources = new List<Source>
        {
            new("metadata", null, null, document.Title + "\n" + document.Summary),
        };
        sources.AddRange(document.Pages.SelectMany(page => page.Texts.Select(text =>
            new Source($"page/{page.Id:N}/{text.Engine}", page.Id, text.Engine, text.Text))));
        var vectors = await embeddings.GenerateAsync(
            sources.Select(source => source.Text).ToArray(),
            AiTaskSource.ForDocument(document.Id),
            cancellationToken).ConfigureAwait(false);
        if (vectors.Count != sources.Count)
            return 0;

        var model = embeddings.Model;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await db.DocumentEmbeddings.Where(e => e.DocumentId == documentId && e.Model == model)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        for (var index = 0; index < sources.Count; index++)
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
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return sources.Count;
    }

    sealed record Source(string Id, Guid? PageId, PageTextEngine? Engine, string Text);
}
