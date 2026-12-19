namespace Kenny.Core.Settings;

/// <summary>
/// The full path of the settings database. Registered by the host from the configuration, not read from
/// <see cref="Configuration.KennyOptions"/>, because the options themselves are built from these settings.
/// </summary>
public sealed record SettingsLocation(string Database);
