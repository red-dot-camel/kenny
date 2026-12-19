namespace Kenny.Core.Jobs;

/// <summary>Where a job is in its lifecycle (docs/design.md, "Job lifecycle").</summary>
public enum JobState
{
    Scanning,
    Processing,
    Review,
    Uploading,
    Finishing,
    Done,
    Failed,
    Cancelled,
}
