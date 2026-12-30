namespace Kenny.Core.Samples;

/// <summary>Progress of the latest sample-document run since the server started.</summary>
public sealed record SampleLoadStatus(
    SampleLoadState State,
    string? Language = null,
    int Total = 0,
    int Added = 0,
    int Existing = 0,
    int Failed = 0);
