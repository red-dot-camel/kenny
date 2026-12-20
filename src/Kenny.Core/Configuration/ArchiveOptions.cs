namespace Kenny.Core.Configuration;

public sealed class ArchiveOptions
{
    /// <summary>The private root for immutable archive originals and derivatives.</summary>
    public string Folder { get; set; } = "/data/archive";
}
