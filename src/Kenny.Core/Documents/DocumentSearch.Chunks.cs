using System.Text.RegularExpressions;
using Kenny.Core.Access;
using Kenny.Core.Data;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace Kenny.Core.Documents;

/// <summary>One retrieved passage of a visible page, with the exact text that a citation may quote.</summary>
public sealed record DocumentChunkHit(
    Guid DocumentId,
    string Title,
    DateOnly? DocumentDate,
    Guid PageId,
    int PageNumber,
    string Engine,
    int Start,
    string Text);

public sealed partial class DocumentSearch
{
    const int ClassicChunksPerDocument = 2;
    const int MaximumClassicPages = 20;

    [GeneratedRegex(@"[\p{L}\p{N}]{3,}")]
    private static partial Regex WordPattern();

    /// <summary>
    /// Returns the best passages for a question across the visible archive. Passages from similarity search and from
    /// classic word matches are combined with reciprocal rank fusion; without vectors the classic passages remain.
    /// </summary>
    public async Task<IReadOnlyList<DocumentChunkHit>> SearchChunksAsync(
        DocumentSearchRequest request, SignedInUser? caller, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        var text = request.Text?.Trim() ?? "";
        if (caller is null || text.Length == 0)
            return [];
        Validate(request, text);

        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.Database.SetCommandTimeout(s_timeout);
        request = await ResolveCorrespondentAsync(db, request, cancellationToken).ConfigureAwait(false);
        var documents = Filter(DocumentReader.VisibleTo(db, caller), request);
        var pool = Math.Max(limit * 3, 30);

        var semantic = await SemanticChunksAsync(db, documents, text, pool, cancellationToken).ConfigureAwait(false);
        var classic = await ClassicChunksAsync(db, documents, request, caller, text, pool, cancellationToken).ConfigureAwait(false);

        var scores = new Dictionary<(Guid Page, string Engine, int Start), (double Score, DocumentChunkHit Hit)>();
        foreach (var list in new[] { semantic, classic })
            for (var rank = 0; rank < list.Count; rank++)
            {
                var hit = list[rank];
                var key = (hit.PageId, hit.Engine, hit.Start);
                var previous = scores.TryGetValue(key, out var seen) ? seen.Score : 0;
                scores[key] = (previous + RankContribution(rank), seen.Hit ?? hit);
            }
        return [.. scores.Values.OrderByDescending(v => v.Score)
            .ThenBy(v => v.Hit.DocumentId).ThenBy(v => v.Hit.PageNumber).ThenBy(v => v.Hit.Start)
            .Take(limit).Select(v => v.Hit)];
    }

    async Task<List<DocumentChunkHit>> SemanticChunksAsync(
        KennyDb db, IQueryable<Document> documents, string text, int pool, CancellationToken cancellationToken)
    {
        if (embeddings is not { Enabled: true } || gate is { IsBackgroundPaused: true })
            return [];
        var model = embeddings.Model;
        var any = from chunk in db.DocumentChunks
                  join document in documents on chunk.DocumentId equals document.Id
                  where chunk.Model == model
                  select chunk.Id;
        if (!await any.AnyAsync(cancellationToken).ConfigureAwait(false))
            return [];
        var generated = await embeddings.GenerateAsync(
            [text],
            new Ai.AiTaskSource(Source: "research", SourceItemId: "embedding-query", SourcePart: 1),
            cancellationToken).ConfigureAwait(false);
        if (generated.Failure is not null)
            return [];
        var query = new Vector(generated.Vectors[0].ToArray());
        var rows = await (
            from chunk in db.DocumentChunks
            join document in documents on chunk.DocumentId equals document.Id
            join source in db.Set<DocumentPageText>() on new { chunk.PageId, chunk.Engine } equals new { source.PageId, source.Engine }
            join page in db.Set<DocumentPage>() on chunk.PageId equals page.Id
            where chunk.Model == model && chunk.DocumentRevision == document.Revision
                && chunk.Start + chunk.Length <= source.Text.Length
            orderby chunk.Vector.CosineDistance(query), chunk.Id
            select new
            {
                chunk.DocumentId,
                document.Title,
                document.DocumentDate,
                chunk.PageId,
                page.Number,
                chunk.Engine,
                chunk.Start,
                Text = source.Text.Substring(chunk.Start, chunk.Length),
            }).Take(pool).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new DocumentChunkHit(
            r.DocumentId, r.Title, r.DocumentDate, r.PageId, r.Number, r.Engine, r.Start, r.Text))];
    }

    async Task<List<DocumentChunkHit>> ClassicChunksAsync(
        KennyDb db, IQueryable<Document> documents, DocumentSearchRequest request, SignedInUser caller, string text,
        int pool, CancellationToken cancellationToken)
    {
        var found = await FindAsync(
            request with { Text = text, Offset = 0, Limit = Math.Min(pool, 100), Sort = DocumentSearchSort.Relevance },
            caller, includeSemantic: false, cancellationToken).ConfigureAwait(false);
        if (found.Hits.Count == 0)
            return [];
        var words = WordPattern().Matches(text).Select(m => m.Value).Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
        var ids = found.Hits.Select(h => h.DocumentId).ToArray();
        var visible = await documents.Where(d => ids.Contains(d.Id))
            .Select(d => d.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var visibleSet = visible.ToHashSet();
        var pages = await (
            from page in db.Set<DocumentPage>()
            where ids.Contains(page.DocumentId)
            select new { page.DocumentId, page.Id, page.Number, Texts = page.Texts.Select(t => new { t.Engine, t.Text }).ToList() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var byDocument = pages.GroupBy(p => p.DocumentId).ToDictionary(g => g.Key, g => g.OrderBy(p => p.Number).ToList());

        var result = new List<DocumentChunkHit>();
        foreach (var hit in found.Hits.Where(h => visibleSet.Contains(h.DocumentId)))
        {
            if (!byDocument.TryGetValue(hit.DocumentId, out var documentPages))
                continue;
            IEnumerable<(Guid Id, int Number, string Engine, string Text)> candidates = documentPages
                .Where(p => hit.Match is not { IsComplete: true, PageId: Guid only } || p.Id == only)
                .Take(MaximumClassicPages)
                .Select(p => (p.Id, p.Number, Preferred: p.Texts.OrderBy(t => EngineOrder(t.Engine)).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.Text))))
                .Where(p => p.Preferred is not null)
                .Select(p => (p.Id, p.Number, p.Preferred!.Engine, p.Preferred.Text));
            var scored = new List<(int Score, DocumentChunkHit Hit)>();
            foreach (var (pageId, number, engine, body) in candidates)
                foreach (var range in PageChunker.Split(body))
                {
                    var passage = body.Substring(range.Start, range.Length);
                    var score = words.Count(w => passage.Contains(w, StringComparison.CurrentCultureIgnoreCase));
                    scored.Add((score, new(hit.DocumentId, hit.Title, hit.DocumentDate, pageId, number, engine, range.Start, passage)));
                }
            result.AddRange(scored.OrderByDescending(s => s.Score).ThenBy(s => s.Hit.PageNumber).ThenBy(s => s.Hit.Start)
                .Take(ClassicChunksPerDocument).Select(s => s.Hit));
        }
        return result;
    }

    static int EngineOrder(string engine) => engine switch
    {
        PageTextEngine.Embedded => 0,
        PageTextEngine.Mistral => 1,
        PageTextEngine.Tesseract => 2,
        _ => 3,
    };
}
