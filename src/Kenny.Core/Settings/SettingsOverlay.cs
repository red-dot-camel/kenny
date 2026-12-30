using Kenny.Core.Configuration;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Settings;

/// <summary>
/// Applies the settings changed in the UI on top of the configuration files and environment, and remembers the values those
/// gave, so the settings page can show and restore the defaults.
/// </summary>
public sealed class SettingsOverlay(SettingsStore store) : IPostConfigureOptions<KennyOptions>
{
    GeneralSettings _defaults = new();
    string _aiProviderDefault = AiProvider.Mistral;

    /// <summary>The general values from the configuration files and environment, before the UI's changes.</summary>
    public GeneralSettings Defaults => Volatile.Read(ref _defaults);

    internal string AiProviderDefault => Volatile.Read(ref _aiProviderDefault);

    public void PostConfigure(string? name, KennyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Volatile.Write(ref _defaults, GeneralSettings.From(options));
        store.General.ApplyTo(options);
        Volatile.Write(ref _aiProviderDefault, options.Ai.Provider);
        if (store.Ai?.Provider is { } provider)
            options.Ai.Provider = provider;
        if (store.Scanners is { } scanners)
        {
            options.Scanners.Clear();
            foreach (var scanner in scanners)
                options.Scanners.Add(scanner);
        }
    }
}
