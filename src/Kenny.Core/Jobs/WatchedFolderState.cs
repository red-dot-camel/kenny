namespace Kenny.Core.Jobs;

/// <summary>Whether the configured network folder is available for intake.</summary>
public enum WatchedFolderState
{
    Disabled,
    Starting,
    Ready,
    Unavailable,
}
