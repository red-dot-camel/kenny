namespace Kenny.Core.Documents;

public sealed record CorrespondentManagementItem(
    int Id,
    string Name,
    int DocumentCount,
    IReadOnlyList<string> Aliases);

public sealed record CorrespondentDocumentPreview(
    Guid Id,
    string Title,
    DateOnly? DocumentDate,
    int CorrespondentId);

public sealed record CorrespondentConsolidationHistory(
    Guid Id,
    int CanonicalId,
    string CanonicalName,
    int MemberCount,
    int DocumentCount,
    DateTimeOffset Created,
    DateTimeOffset? Undone);
