namespace Kenny.Core.Documents;

/// <summary>One term of a query with its folded words.</summary>
internal sealed record SearchTerm(SearchTermKind Kind, string Typed, IReadOnlyList<string> Words)
{
    /// <summary>The words without anything between them: <c>re2025004231</c> for <c>RE-2025-004231</c>.</summary>
    public string Joined { get; } = string.Concat(Words);

    public decimal? Amount { get; init; }

    /// <summary>First and last day of a date or year.</summary>
    public (DateOnly From, DateOnly Through)? Days { get; init; }

    /// <summary>1 to 12 for a month without a year.</summary>
    public int? Month { get; init; }

    public bool MayVary => Kind is SearchTermKind.Word or SearchTermKind.Hyphenated;

    /// <summary>Without exactly this, a result would answer another question.</summary>
    public bool IsEssential => Kind is SearchTermKind.Phrase or SearchTermKind.Identifier or SearchTermKind.Amount or SearchTermKind.Date;
}
