using Kenny.Core.Configuration;
using Kenny.Core.Escl;

namespace Kenny.Core.Jobs;

/// <summary>A job's row in the job store: state and metadata, never document content.</summary>
public sealed class Job
{
    /// <summary>32 lower-case hex digits; also the name of the job folder.</summary>
    public required string Id { get; init; }

    /// <summary>Paperless user name of the person who started the job (decision 12: only in kenny).</summary>
    public required string User { get; init; }

    public required string Scanner { get; init; }
    public required string Preset { get; init; }
    public ScanMode Mode { get; init; }
    public JobState State { get; set; }

    /// <summary>A scan of this job is running on the scanner.</summary>
    public bool Scanning { get; set; }

    /// <summary>Why the last scan ended early; null after a complete scan.</summary>
    public ScanProblem? ScanProblem { get; set; }

    public int Pages { get; set; }
    public DateTimeOffset Created { get; init; }
    public DateTimeOffset Updated { get; set; }

    /// <summary>A copy for callers outside the store, so they cannot change tracked state.</summary>
    public Job Copy() => (Job)MemberwiseClone();
}
