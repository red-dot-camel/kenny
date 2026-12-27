namespace Kenny.Core.Documents;

/// <summary>A visible archive hit and, for a text search, its best matching passage.</summary>
public sealed record DocumentSearchHit(Guid DocumentId, string Title, DateOnly? DocumentDate, DocumentSearchHit.Passage? Match)
{
    /// <summary>A page citation, or a match in the title, the summary or an imported text when no page is set.</summary>
    public sealed record Passage(Guid? PageId, int? PageNumber, IReadOnlyList<Span> Spans)
    {
        /// <summary>The number of pages with at least one of the words.</summary>
        public int MatchingPages { get; init; }

        /// <summary>Whether the page alone contains everything that the document matched.</summary>
        public bool IsComplete { get; init; }
    }

    /// <summary>Plain text, never HTML. Render this as text even when highlighted.</summary>
    public sealed record Span(string Text, bool Highlighted);
}
