namespace Kenny.Core.Documents;

/// <summary>The outcome of resolving a typed correspondent name.</summary>
public sealed record CorrespondentResolution(
    string Input,
    string NormalizedInput,
    CorrespondentResolutionKind Kind,
    int? CorrespondentId = null,
    string? CanonicalName = null,
    bool Created = false,
    IReadOnlyList<CorrespondentCandidate>? Candidates = null)
{
    public IReadOnlyList<CorrespondentCandidate> Suggestions => Candidates ?? [];
}

public enum CorrespondentResolutionKind
{
    Resolved,
    Ambiguous,
    New,
}

public sealed record CorrespondentCandidate(
    int CorrespondentId,
    string Name,
    CorrespondentMatchStrength Strength,
    string Reason,
    double Similarity);

public enum CorrespondentMatchStrength
{
    Exact,
    Strong,
    Possible,
}
