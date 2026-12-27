namespace Kenny.Core.Documents;

/// <summary>An unresolved similarity suggestion retained after a new correspondent is accepted.</summary>
public sealed class CorrespondentPendingMatch
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required int CorrespondentId { get; init; }
    public required string InputName { get; init; }
    public required string NormalizedName { get; init; }
    public int[] CandidateIds { get; init; } = [];
    public required string Source { get; init; }
    public string? SourceItemId { get; init; }
    public Guid? DocumentId { get; init; }
    public CorrespondentPendingMatchState State { get; set; }
    public DateTimeOffset Created { get; init; }
    public DateTimeOffset? Resolved { get; set; }
}

public enum CorrespondentPendingMatchState
{
    Pending,
    Confirmed,
    KeptSeparate,
}
