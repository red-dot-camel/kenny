using System.Collections.Concurrent;

namespace Kenny.Core.Jobs;

/// <summary>Keeps transient AI progress for open jobs and announces each change.</summary>
public sealed class JobAiProgressStore(JobEvents events)
{
    readonly ConcurrentDictionary<string, JobAiProgress> _progress = new(StringComparer.Ordinal);

    public JobAiProgress? Get(string jobId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        return _progress.GetValueOrDefault(jobId);
    }

    public void Report(string jobId, JobAiProgress progress)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        ArgumentNullException.ThrowIfNull(progress);
        _progress[jobId] = progress;
        events.Raise(jobId);
    }

    public void Clear(string jobId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        if (_progress.TryRemove(jobId, out _))
            events.Raise(jobId);
    }
}
