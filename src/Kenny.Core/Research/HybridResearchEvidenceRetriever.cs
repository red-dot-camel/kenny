using Kenny.Core.Access;
using Kenny.Core.Documents;

namespace Kenny.Core.Research;

/// <summary>Retrieves evidence with Q1 hybrid ranking while retaining classic fallback and strict scope filtering.</summary>
public sealed class HybridResearchEvidenceRetriever(DocumentSearch search, DocumentReader reader)
    : IResearchEvidenceRetriever
{
    const int MaxDocuments = 100;
    const int MaxPages = 100;
    const int MaxCharacters = 100_000;
    const int ChunkLimit = 14;

    public async Task<ResearchEvidenceSet> RetrieveAsync(
        ResearchWorkspaceState workspace,
        string question,
        SignedInUser? caller,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        if (caller is null)
            return new([]);
        if (workspace.SelectedIds.Count > MaxDocuments)
            return new([], true);
        if (workspace.SelectedIds.Count == 0)
            return await PassagesAsync(workspace, question, caller, cancellationToken).ConfigureAwait(false);

        var visible = await search.SearchAsync(workspace.Filters with
        {
            DocumentIds = workspace.SelectedIds,
            Limit = workspace.SelectedIds.Count > 0 ? 100 : workspace.Filters.Limit,
            Offset = workspace.SelectedIds.Count > 0 ? 0 : workspace.Filters.Offset,
        }, caller, cancellationToken).ConfigureAwait(false);
        if (visible.Count == 0)
            return new([]);
        var visibleIds = visible.Select(h => h.DocumentId).ToHashSet();
        var ranked = await search.SearchAsync(workspace.Filters with
        {
            Text = question,
            DocumentIds = visibleIds.ToArray(),
            Offset = 0,
            Limit = Math.Max(visible.Count, 25),
        }, caller, cancellationToken).ConfigureAwait(false);
        var hits = ranked.Count == 0 ? visible : ranked;

        var pages = new List<ResearchEvidence>();
        foreach (var hit in hits)
        {
            var document = await reader.GetAsync(hit.DocumentId, caller, cancellationToken).ConfigureAwait(false);
            if (document is null)
                continue;
            // A question may match a page only in part, with the rest of its words elsewhere in the document.
            IEnumerable<DocumentDetails.Page> matches = hit.Match is { IsComplete: true, PageId: Guid pageId }
                ? document.Pages.Where(p => p.Id == pageId)
                : document.Pages;
            foreach (var page in matches)
            {
                var text = PreferredText(page);
                if (text is null)
                    continue;
                pages.Add(new(document.Id, page.Id, page.Number, document.Title, document.DocumentDate, text));
                if (pages.Count > MaxPages || pages.Sum(p => p.Text.Length) > MaxCharacters)
                    return new([], true);
            }
        }
        return new(pages);
    }

    // Without a hand-picked selection the question is answered from the best passages of the whole visible scope.
    async Task<ResearchEvidenceSet> PassagesAsync(
        ResearchWorkspaceState workspace, string question, SignedInUser caller, CancellationToken cancellationToken)
    {
        var hits = await search.SearchChunksAsync(
            workspace.Filters with { Text = question, Offset = 0 }, caller, ChunkLimit, cancellationToken).ConfigureAwait(false);
        return new(hits.Select(h => new ResearchEvidence(h.DocumentId, h.PageId, h.PageNumber, h.Title, h.DocumentDate, h.Text)).ToList());
    }

    static string? PreferredText(DocumentDetails.Page page) =>
        page.Texts.OrderBy(t => t.Engine switch
        {
            PageTextEngine.Embedded => 0,
            PageTextEngine.Mistral => 1,
            PageTextEngine.Tesseract => 2,
            _ => 3,
        }).FirstOrDefault()?.Text;
}
