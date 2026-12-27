using Kenny.Core.Documents;

namespace Kenny.Core.Research;

/// <summary>The persisted workspace and one grouped, bounded page of current archive results out of <paramref name="Total"/>.</summary>
public sealed record ResearchWorkspaceSnapshot(
    ResearchWorkspaceState State,
    ResearchFilterOptions Options,
    IReadOnlyList<ResearchGroup> Groups,
    int ResultCount,
    int Total,
    DocumentSearchPrecision Precision,
    IReadOnlyList<ResearchSelectedDocument> SelectedDocuments);
