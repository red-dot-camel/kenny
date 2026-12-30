namespace Kenny.Core.Samples;

/// <summary>Whether a sample-document run was started.</summary>
public enum SampleStartOutcome
{
    Started,
    /// <summary>The caller is not an active administrator, or the erase confirmation was wrong.</summary>
    Refused,
    UnknownLanguage,
    AlreadyRunning,
    /// <summary>Work is still running or another Kenny process is connected.</summary>
    Busy,
    /// <summary>The erase failed and may be incomplete.</summary>
    EraseFailed,
}
