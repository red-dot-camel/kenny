using Kenny.Core.Paperless;

namespace Kenny.Core.Settings;

/// <summary>The outcome of saving a settings page: saved when there are no problems.</summary>
public sealed record SettingsSaveResult(IReadOnlyList<SettingsProblem> Problems, PaperlessProblem? Paperless = null)
{
    public bool Saved => Problems.Count == 0;

    public static SettingsSaveResult Ok { get; } = new([]);
}
