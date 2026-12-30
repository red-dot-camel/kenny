using Kenny.Core.Configuration;

namespace Kenny.Core.Settings;

internal sealed record AiSettingsSection(string? Provider, string? ProtectedKey, string? KeyHost, LocalAiOptions? Local = null);
