namespace Kenny.Core.Documents;

public enum CorrespondentCommandStatus
{
    Saved,
    NotFound,
    Forbidden,
    Invalid,
    Conflict,
}

public sealed record CorrespondentCommandResult(
    CorrespondentCommandStatus Status,
    Guid? ConsolidationId = null,
    IReadOnlyList<int>? NameTakenBy = null);
