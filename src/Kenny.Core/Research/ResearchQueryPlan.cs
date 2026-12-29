namespace Kenny.Core.Research;

/// <summary>A bounded set of searches used to gather evidence for one question.</summary>
public sealed record ResearchQueryPlan(
    ResearchQueryKind Kind,
    IReadOnlyList<ResearchQuery> Queries,
    ResearchQuery? Refinement);
