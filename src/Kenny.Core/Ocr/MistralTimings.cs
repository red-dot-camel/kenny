namespace Kenny.Core.Ocr;

/// <summary>Retries of Mistral requests. Tests pass shorter ones.</summary>
public sealed record MistralTimings
{
    public int Attempts { get; init; } = 3;

    /// <summary>First wait before a retry; it doubles, plus up to half of it as jitter.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Longest wait kenny accepts from a <c>Retry-After</c> header.</summary>
    public TimeSpan MaxRetryAfter { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromMinutes(3);
}
