namespace Kenny.Core.Configuration;

public sealed class ContextOptions
{
    /// <summary>Domain context in OmNom's format, mounted read-only. The real file stays outside Git.</summary>
    public string File { get; set; } = "/config/context.json";
}
