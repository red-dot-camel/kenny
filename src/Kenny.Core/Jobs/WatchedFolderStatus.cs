namespace Kenny.Core.Jobs;

/// <summary>A name- and path-free view of watched-folder intake for the settings page.</summary>
public sealed record WatchedFolderStatus(
    WatchedFolderState State,
    int Waiting,
    int Failed,
    DateTimeOffset? LastChecked);
