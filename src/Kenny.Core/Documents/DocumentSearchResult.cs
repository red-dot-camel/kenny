namespace Kenny.Core.Documents;

/// <summary>One page of visible hits, the number of all visible hits, and how closely they match.</summary>
public sealed record DocumentSearchResult(IReadOnlyList<DocumentSearchHit> Hits, int Total, DocumentSearchPrecision Precision)
{
    public static DocumentSearchResult Empty { get; } = new([], 0, DocumentSearchPrecision.Direct);
}
