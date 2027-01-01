using Kenny.Core.Documents;

namespace Kenny.Core.Maintenance;

/// <summary>A privacy-filtered view of a maintenance session with its currently visible items and change results.</summary>
public sealed record MaintenanceSessionSnapshot(
    Guid Id,
    MaintenanceSessionState State,
    int CurrentVisibleDocumentCount,
    DateTimeOffset Created,
    DateTimeOffset Updated,
    IReadOnlyList<MaintenanceSessionItemSnapshot> Items,
    bool HasUnavailableItems = false,
    bool HasSkippableUnavailableItems = false)
{
    /// <summary>The persisted outcome of one document in a confirmed change.</summary>
    public sealed record Change(
        Guid DocumentId,
        MaintenanceSessionChangeState State,
        int? CorrectionRevision,
        DateTimeOffset? Completed);
}

/// <summary>A public item alias used by session consumers.</summary>
public sealed record MaintenanceSessionItemSnapshot(
    Guid Id,
    string SuggestionId,
    MaintenanceSuggestionKind Kind,
    MaintenanceImpact Impact,
    int ImpactScore,
    int Rank,
    IReadOnlyList<Guid> DocumentIds,
    IReadOnlyList<MaintenanceEvidence> Evidence,
    MaintenanceSessionDecision? Decision,
    MaintenanceSessionItemState State,
    bool StopAfter,
    string? Problem,
    IReadOnlyList<MaintenanceSessionSnapshot.Change> Changes);

/// <summary>One confirmed draft from the D8 editor, keyed to a document in the previewed scope.</summary>
public sealed record MaintenanceSessionDraft(Guid DocumentId, DocumentCorrectionDraft Draft);

/// <summary>The outcome of a maintenance command, including any D8 preflight failures.</summary>
public sealed record MaintenanceSessionCommandResult(
    MaintenanceSessionCommandStatus Status,
    MaintenanceSessionSnapshot? Session,
    IReadOnlyList<MaintenanceSessionCheck> Checks);

/// <summary>A preflight result for one draft in the confirmed scope.</summary>
public sealed record MaintenanceSessionCheck(
    Guid DocumentId,
    DocumentCorrectionStatus Status,
    IReadOnlyList<DocumentEditProblem> Problems);

/// <summary>The coarse result of a session operation.</summary>
public enum MaintenanceSessionCommandStatus
{
    Saved,
    NotFound,
    Invalid,
    Conflict,
    Completed,
    Stopped,
}
