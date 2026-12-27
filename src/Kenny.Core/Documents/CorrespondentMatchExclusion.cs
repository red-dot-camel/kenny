namespace Kenny.Core.Documents;

/// <summary>A persistent user decision that two correspondent identities are different.</summary>
public sealed class CorrespondentMatchExclusion
{
    public int Id { get; init; }
    public required int LeftCorrespondentId { get; init; }
    public required int RightCorrespondentId { get; init; }
    public DateTimeOffset Created { get; init; }
}
