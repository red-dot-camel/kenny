namespace Kenny.Core.Configuration;

/// <summary>Stable AI provider keys.</summary>
public static class AiProvider
{
    public const string None = "None";
    public const string Mistral = "Mistral";

    public static bool Enabled(string provider) =>
        !string.Equals(provider, None, StringComparison.Ordinal);
}
