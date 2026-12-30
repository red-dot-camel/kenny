namespace Kenny.Core.Configuration;

/// <summary>Stable AI provider keys.</summary>
public static class AiProvider
{
    public const string None = "None";
    public const string Mistral = "Mistral";
    public const string Local = "Local";
    public const string OpenAiCompatible = "OpenAiCompatible";

    public static bool Enabled(string provider) =>
        !string.Equals(provider, None, StringComparison.Ordinal);

    public static bool IsLocalEndpoint(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
        && (uri.IsLoopback || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase));

    public static bool IsLocal(string provider, string endpoint) =>
        provider == Local || (provider == OpenAiCompatible && IsLocalEndpoint(endpoint));
}
