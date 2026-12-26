namespace Kenny.Core.Help;

/// <summary>The help center's categories in display order. Their titles are in the web message catalogs as <c>HelpCategory.{id}</c>.</summary>
public static class HelpCategories
{
    public const string GettingStarted = "getting-started";
    public const string Scanning = "scanning";
    public const string Processing = "processing";
    public const string Organizing = "organizing";
    public const string Searching = "searching";
    public const string Troubleshooting = "troubleshooting";
    public const string Settings = "settings";
    public const string Data = "data";
    public const string Privacy = "privacy";

    public static IReadOnlyList<string> All { get; } =
    [
        GettingStarted, Scanning, Processing, Organizing, Searching, Troubleshooting, Settings, Data, Privacy,
    ];
}
