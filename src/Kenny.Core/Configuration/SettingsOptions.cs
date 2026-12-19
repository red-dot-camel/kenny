namespace Kenny.Core.Configuration;

/// <summary>Where the settings changed in the UI are kept (docs/design.md, "Settings").</summary>
public sealed class SettingsOptions
{
    /// <summary>
    /// SQLite file with the settings changed in the UI. Separate from the job database, because that one is recreated when
    /// its schema changes (until migrations exist), and settings must survive that.
    /// </summary>
    public string Database { get; set; } = "/data/settings.db";
}
