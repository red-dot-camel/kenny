using System.Collections;
using System.Globalization;
using System.Resources;
using Kenny.Core.Access;
using Kenny.Core.Escl;
using Kenny.Web;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Web;

public sealed class LocalizationTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static readonly Dictionary<string, string?> Settings = new()
    {
        ["Kenny:Paperless:Url"] = "http://paperless-dev-webserver-1:8000",
        ["Kenny:Ocr:TestDocumentsOnly"] = "true",
    };

    [Fact]
    public async Task Account_language_drives_the_request_culture_and_html_language()
    {
        await using var app = new KennyWebFactory(Settings, signedIn: false);
        var accounts = app.Services.GetRequiredService<AccountService>();
        var account = await accounts.CreateAsync("erika", "Erika", "lange-passphrase-1", isAdmin: false, actorId: null, Ct);
        await accounts.SetLanguageAsync(account.Account!.Id, UiLanguage.German, Ct);
        using var client = app.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = true });

        using var signIn = await SignInAsync(client, "erika", "lange-passphrase-1");
        var home = await signIn.Content.ReadAsStringAsync(Ct);

        Assert.Contains("<html lang=\"de\">", home, StringComparison.Ordinal);
        Assert.Contains("Wie kann Kenny helfen?", home, StringComparison.Ordinal);
        Assert.Contains("Abmelden", home, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Existing_session_observes_a_language_change_without_a_new_sign_in()
    {
        await using var app = new KennyWebFactory(Settings, signedIn: false);
        var accounts = app.Services.GetRequiredService<AccountService>();
        var account = await accounts.CreateAsync("erika", "Erika", "lange-passphrase-1", isAdmin: false, actorId: null, Ct);
        using var client = app.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var signedIn = await SignInAsync(client, "erika", "lange-passphrase-1");

        await accounts.SetLanguageAsync(account.Account!.Id, UiLanguage.German, Ct);
        var home = await client.GetStringAsync(new Uri("/", UriKind.Relative), Ct);

        Assert.Contains("<html lang=\"de\">", home, StringComparison.Ordinal);
        Assert.Contains("Wie kann Kenny helfen?", home, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Anonymous_requests_stay_English_even_with_a_German_accept_language_header()
    {
        await using var app = new KennyWebFactory(Settings, signedIn: false);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("de-DE,de;q=0.9");

        var page = await client.GetStringAsync(new Uri("/sign-in", UriKind.Relative), Ct);

        Assert.Contains("<html lang=\"en\">", page, StringComparison.Ordinal);
        Assert.Contains("Sign in with your Kenny account.", page, StringComparison.Ordinal);
    }

    [Fact]
    public void English_and_German_catalogs_have_the_same_keys()
    {
        var resources = new ResourceManager("Kenny.Web.Resources.Messages", typeof(Messages).Assembly);
        var english = Keys(resources.GetResourceSet(CultureInfo.InvariantCulture, true, true));
        var german = Keys(resources.GetResourceSet(CultureInfo.GetCultureInfo(UiLanguage.German), true, false));

        Assert.NotEmpty(english);
        Assert.Equal(english, german);
    }

    [Fact]
    public void Messages_use_the_current_UI_culture()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization(options => options.ResourcesPath = "Resources");
        services.AddSingleton<Messages>();
        using var provider = services.BuildServiceProvider();
        var messages = provider.GetRequiredService<Messages>();
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(UiLanguage.German);

            Assert.Equal("Startseite", messages["Navigation.Home"]);
            Assert.Equal("Bereit, Einzug leer", messages.For(new ScannerStatus(ScannerState.Idle, AdfState.Empty)));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Usd_uses_the_active_number_culture_without_changing_currency()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization(options => options.ResourcesPath = "Resources");
        services.AddSingleton<Messages>();
        using var provider = services.BuildServiceProvider();
        var messages = provider.GetRequiredService<Messages>();
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(UiLanguage.German);

            var amount = messages.Usd(1.5m);

            Assert.Contains(",", amount, StringComparison.Ordinal);
            Assert.EndsWith("$", amount, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    static string[] Keys(ResourceSet? set)
    {
        Assert.NotNull(set);
        return set.Cast<DictionaryEntry>().Select(e => (string)e.Key).Order(StringComparer.Ordinal).ToArray();
    }

    static async Task<HttpResponseMessage> SignInAsync(HttpClient client, string username, string password)
    {
        var page = await client.GetStringAsync(new Uri("/sign-in", UriKind.Relative), Ct);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Field(page, "__RequestVerificationToken"),
            ["_handler"] = Field(page, "_handler"),
            ["Form.Username"] = username,
            ["Form.Password"] = password,
        });
        return await client.PostAsync(new Uri("/sign-in", UriKind.Relative), form, Ct);
    }

    static string Field(string html, string name)
    {
        var marker = $"name=\"{name}\" value=\"";
        var start = html.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Missing field {name}.");
        start += marker.Length;
        return html[start..html.IndexOf('"', start)];
    }
}
