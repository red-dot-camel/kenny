namespace Kenny.Core.Jobs;

/// <summary>Privacy-safe live progress for one AI task that belongs to a job.</summary>
public sealed record JobAiProgress(
    JobAiProgress.TaskKind Task,
    JobAiProgress.StageKind Stage,
    int? Attempt = null,
    int? MaximumAttempts = null,
    JobAiProgress.RetryReasonKind? RetryReason = null,
    int? ItemCount = null,
    TimeSpan? RetryDelay = null)
{
    public enum TaskKind
    {
        Metadata,
        Tags,
    }

    public enum StageKind
    {
        Preparing,
        Requesting,
        Validating,
        Retrying,
    }

    public enum RetryReasonKind
    {
        RateLimited,
        TemporaryProviderFailure,
        InvalidReply,
        TokenLimit,
    }
}
