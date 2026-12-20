using Kenny.Core.Access;

namespace Kenny.Core.Research;

/// <summary>
/// Retrieves answer evidence inside the authenticated research scope. Q1 can replace the R1 implementation without
/// changing cited-answer validation or the UI.
/// </summary>
public interface IResearchEvidenceRetriever
{
    Task<ResearchEvidenceSet> RetrieveAsync(
        ResearchWorkspaceState workspace,
        string question,
        SignedInUser? caller,
        CancellationToken cancellationToken);
}
