namespace Kenny.Core.Research;

/// <summary>A verified answer. Unknown or unvalidated model output never reaches this shape.</summary>
public sealed record ResearchAnswer(
    ResearchAnswerStatus Status,
    IReadOnlyList<ResearchClaim> Claims,
    ResearchArithmeticResult? Arithmetic,
    string? Explanation,
    int SearchedPages = 0,
    int UsedPages = 0,
    ResearchAnswerProblem? Problem = null);
