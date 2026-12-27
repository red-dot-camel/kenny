namespace Kenny.Core.Documents;

/// <summary>One bounded pair of existing identities that a person may review as a possible duplicate.</summary>
public sealed record CorrespondentDuplicateGroup(
    CorrespondentDuplicateMember First,
    CorrespondentDuplicateMember Second,
    CorrespondentMatchStrength Strength,
    CorrespondentDuplicateReason Reason);

public sealed record CorrespondentDuplicateMember(
    int CorrespondentId,
    string Name,
    int DocumentCount,
    IReadOnlyList<string> Aliases);

public enum CorrespondentDuplicateReason
{
    Formatting,
    Alias,
    LegalSuffix,
    ReorderedTokens,
    SimilarSpelling,
}
