namespace Kenny.Core.Research;

/// <summary>The user-facing reason Kenny could not return a reliable answer.</summary>
public enum ResearchAnswerProblem
{
    ScopeUnavailable,
    AiDisabled,
    DailyLimit,
    PlanningFailed,
    ScopeTooLarge,
    NoEvidence,
    ProviderUnavailable,
    InvalidEvidence,
    InsufficientEvidence,
}
