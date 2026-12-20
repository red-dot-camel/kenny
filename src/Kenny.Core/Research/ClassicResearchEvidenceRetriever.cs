using Kenny.Core.Access;
using Kenny.Core.Documents;

namespace Kenny.Core.Research;

/// <summary>The R1-backed evidence adapter. It is replaceable by Q1 hybrid retrieval through its interface.</summary>
public sealed class ClassicResearchEvidenceRetriever(DocumentSearch search, DocumentReader reader)
    : IResearchEvidenceRetriever
{
    const int MaxPages = 100;
    const int MaxCharacters = 100_000;

    public async Task<ResearchEvidenceSet> RetrieveAsync(
        ResearchScope scope,
        string question,
        SignedInUser? caller,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        scope.Validate();
        if (caller is null)
            return new([]);

        IReadOnlyList<DocumentSearchHit> hits;
        if (scope.SelectedDocumentIds.Count > 0)
            hits = await VisibleSelectionAsync(scope, caller, cancellationToken).ConfigureAwait(false);
        else
        {
            var visible = await search.SearchAsync(scope.Search with { Offset = 0, Limit = 25 },
                caller, cancellationToken).ConfigureAwait(false);
            if (visible.Count == 0)
                return new([]);
            var visibleIds = visible.Select(h => h.DocumentId).ToHashSet();
            var ranked = await search.SearchAsync(scope.Search with { Text = question, Offset = 0, Limit = 25 },
                caller, cancellationToken).ConfigureAwait(false);
            hits = ranked.Where(h => visibleIds.Contains(h.DocumentId)).ToArray();
            if (hits.Count == 0)
                hits = visible;
        }

        var selected = scope.SelectedDocumentIds.ToHashSet();
        var pages = new List<ResearchEvidence>();
        foreach (var hit in hits)
        {
            if (selected.Count > 0 && !selected.Contains(hit.DocumentId))
                continue;
            var document = await reader.GetAsync(hit.DocumentId, caller, cancellationToken).ConfigureAwait(false);
            if (document is null)
                continue;
            IEnumerable<DocumentDetails.Page> matches = hit.Match?.PageId is Guid pageId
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

    async Task<IReadOnlyList<DocumentSearchHit>> VisibleSelectionAsync(
        ResearchScope scope,
        SignedInUser caller,
        CancellationToken cancellationToken)
    {
        var selected = scope.SelectedDocumentIds.ToHashSet();
        var visible = new List<DocumentSearchHit>();
        var offset = 0;
        while (visible.Count < selected.Count)
        {
            var hits = await search.SearchAsync(scope.Search with
            {
                Text = null,
                Offset = offset,
                Limit = 100,
            }, caller, cancellationToken).ConfigureAwait(false);
            visible.AddRange(hits.Where(h => selected.Contains(h.DocumentId)));
            if (hits.Count == 0)
                break;
            offset += hits.Count;
        }
        return visible;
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
