namespace Kenny.Core.Paperless;

/// <summary>Timeouts and retries of Paperless requests (docs/design.md, "Upload to Paperless"). Tests pass shorter ones.</summary>
public sealed record PaperlessTimings
{
    /// <summary>Attempts for reads and other repeatable requests; together the waits come to about a minute.</summary>
    public int Attempts { get; init; } = 6;

    /// <summary>First wait before a retry; it doubles, plus up to half of it as jitter.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The upload sends the whole PDF.</summary>
    public TimeSpan UploadTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Wait between two questions about the consumption task.</summary>
    public TimeSpan TaskPoll { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>A task pending longer than this fails the job with <see cref="PaperlessProblem.StillProcessing"/>.</summary>
    public TimeSpan TaskTimeout { get; init; } = TimeSpan.FromMinutes(10);
}
