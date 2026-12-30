using Kenny.Core.Configuration;

namespace Kenny.Core.Settings;

/// <summary>Editable AI settings with no credential material.</summary>
public sealed record AiSettingsState(string Provider, LocalAiOptions Local);
