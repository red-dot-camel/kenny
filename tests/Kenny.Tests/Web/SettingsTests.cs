using Kenny.Core.Configuration;
using Kenny.Core.Settings;
using Kenny.Tests.Paperless;
using Kenny.Web;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kenny.Tests.Web;

public sealed class SettingsTests
{
    static readonly Dictionary<string, string?> Settings = new()
    {
        ["Kenny:Paperless:Url"] = "http://paperless-dev-webserver-1:8000",
        ["Kenny:Paperless:TestTargets:0"] = "http://paperless-dev-webserver-1:8000",
        ["Kenny:Ocr:TestDocumentsOnly"] = "true",
    };

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static FakePaperless Paperless()
    {
        var paperless = new FakePaperless();
        var users = paperless.AddGroup("kenny-users");
        var scanners = paperless.AddGroup("scanner-people");
        paperless.AddGroup("others");
        paperless.AddUser(TestUser.Username, "egal", users.Id, scanners.Id);
        return paperless;
    }

    static GeneralSettings Changed(SettingsEditor editor, Func<GeneralSettings, GeneralSettings> change) => change(editor.General);

    [Fact]
    public async Task Saved_general_settings_apply_at_once_without_a_restart()
    {
        await using var app = new KennyWebFactory(Settings, paperless: Paperless());
        var editor = app.Services.GetRequiredService<SettingsEditor>();
        var monitor = app.Services.GetRequiredService<IOptionsMonitor<KennyOptions>>();
        var moment = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal("dd.MM.yyyy", monitor.CurrentValue.Display.DateFormat);

        var result = await editor.SaveGeneralAsync(Changed(editor, g => g with { DateFormat = "yyyy-MM-dd", DailyLimitUsd = 3.5m, SessionDays = 7 }), TestUser.Username, Ct);

        Assert.True(result.Saved);
        Assert.Equal("yyyy-MM-dd", monitor.CurrentValue.Display.DateFormat);
        Assert.Equal(3.5m, monitor.CurrentValue.Mistral.DailyLimitUsd);
        Assert.StartsWith("2026-12-26", app.Services.GetRequiredService<DateDisplay>().Date(moment), StringComparison.Ordinal);
        // The sign-in cookie's lifetime follows too.
        var cookie = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieAuthenticationDefaults.AuthenticationScheme);
        Assert.Equal(TimeSpan.FromDays(7), cookie.ExpireTimeSpan);
        Assert.Equal(TestUser.Username, editor.GeneralChange?.ChangedBy);
    }

    [Fact]
    public async Task Values_equal_to_the_defaults_are_stored_unset_so_the_files_still_apply()
    {
        await using var app = new KennyWebFactory(Settings, paperless: Paperless());
        var editor = app.Services.GetRequiredService<SettingsEditor>();
        var store = app.Services.GetRequiredService<SettingsStore>();
        await editor.SaveGeneralAsync(Changed(editor, g => g with { RetentionDays = 30 }), TestUser.Username, Ct);

        var result = await editor.SaveGeneralAsync(Changed(editor, g => g with { RetentionDays = 14 }), TestUser.Username, Ct);

        Assert.True(result.Saved);
        Assert.Equal(new GeneralSettings(), store.General);
        Assert.Equal(14, editor.General.RetentionDays);
    }

    [Theory]
    [InlineData("MM.yyyy", SettingsProblem.DateFormat)]
    [InlineData("", SettingsProblem.DateFormat)]
    public async Task An_invalid_value_is_not_saved(string dateFormat, SettingsProblem expected)
    {
        await using var app = new KennyWebFactory(Settings, paperless: Paperless());
        var editor = app.Services.GetRequiredService<SettingsEditor>();

        var result = await editor.SaveGeneralAsync(Changed(editor, g => g with { DateFormat = dateFormat, RetentionDays = 0 }), TestUser.Username, Ct);

        Assert.Equal([expected, SettingsProblem.RetentionDays], result.Problems);
        Assert.Equal("dd.MM.yyyy", editor.General.DateFormat);
        Assert.Null(editor.GeneralChange);
    }

    [Theory]
    [InlineData("does-not-exist", SettingsProblem.SignInGroupMissing)]
    [InlineData("others", SettingsProblem.NotInSignInGroup)]
    public async Task A_sign_in_group_that_would_lock_the_user_out_is_refused(string group, SettingsProblem expected)
    {
        await using var app = new KennyWebFactory(Settings, paperless: Paperless());
        var editor = app.Services.GetRequiredService<SettingsEditor>();

        var result = await editor.SaveGeneralAsync(Changed(editor, g => g with { SignInGroup = group }), TestUser.Username, Ct);

        Assert.Equal([expected], result.Problems);
        Assert.Equal("kenny-users", editor.General.SignInGroup);
    }

    [Fact]
    public async Task A_sign_in_group_that_includes_the_user_is_saved()
    {
        await using var app = new KennyWebFactory(Settings, paperless: Paperless());
        var editor = app.Services.GetRequiredService<SettingsEditor>();

        var result = await editor.SaveGeneralAsync(Changed(editor, g => g with { SignInGroup = "scanner-people" }), TestUser.Username, Ct);

        Assert.True(result.Saved);
        Assert.Equal("scanner-people", app.Services.GetRequiredService<IOptionsMonitor<KennyOptions>>().CurrentValue.Paperless.SignInGroup);
    }

    [Fact]
    public async Task Saved_settings_survive_a_restart()
    {
        using var folder = new TempFolder();
        var location = new SettingsLocation(Path.Combine(folder.Path, "data", "settings.db"));
        using (var store = new SettingsStore(location, TimeProvider.System, NullLogger<SettingsStore>.Instance))
            await store.SaveGeneralAsync(new GeneralSettings { TimeFormat = "HH:mm:ss" }, "tester", Ct);

        using var restarted = new SettingsStore(location, TimeProvider.System, NullLogger<SettingsStore>.Instance);

        Assert.Equal("HH:mm:ss", restarted.General.TimeFormat);
        Assert.Equal("tester", restarted.GeneralChange?.ChangedBy);
    }

    [Fact]
    public async Task Settings_page_shows_the_values_in_effect()
    {
        await using var app = new KennyWebFactory(Settings, paperless: Paperless());
        using var client = app.CreateClient();

        var html = await client.GetStringAsync(new Uri("/settings", UriKind.Relative), Ct);

        Assert.Contains("value=\"dd.MM.yyyy\"", html, StringComparison.Ordinal);
        Assert.Contains("value=\"kenny-users\"", html, StringComparison.Ordinal);
        Assert.Contains("Mistral limit per day", html, StringComparison.Ordinal);
    }
}
