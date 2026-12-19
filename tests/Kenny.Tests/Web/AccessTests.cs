using System.Net;
using System.Text.RegularExpressions;
using Kenny.Tests.Paperless;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Kenny.Tests.Web;

public sealed partial class AccessTests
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
        var group = paperless.AddGroup("kenny-users");
        paperless.AddUser("erika", "richtig-123", group.Id);
        paperless.AddUser("max", "auch-richtig");
        return paperless;
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/jobs/0123456789abcdef0123456789abcdef")]
    [InlineData("/jobs/0123456789abcdef0123456789abcdef/pages/1")]
    [InlineData("/jobs/0123456789abcdef0123456789abcdef/document.pdf")]
    public async Task Pages_and_images_need_a_signed_in_user(string path)
    {
        await using var app = new KennyWebFactory(Settings, signedIn: false);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/sign-in?ReturnUrl=", response.Headers.Location?.PathAndQuery ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Job_start_without_sign_in_is_refused()
    {
        await using var app = new KennyWebFactory(Settings, signedIn: false);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["scanner"] = "x", ["preset"] = "y" });

        using var response = await client.PostAsync(new Uri("/jobs", UriKind.Relative), form, Ct);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("/sign-in", response.Headers.Location?.PathAndQuery ?? "/sign-in", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Health_check_and_sign_in_page_need_no_sign_in()
    {
        await using var app = new KennyWebFactory(Settings, signedIn: false);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var health = await client.GetAsync(new Uri("/healthz", UriKind.Relative), Ct);
        var page = await client.GetStringAsync(new Uri("/sign-in", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Contains("Paperless username and password", page, StringComparison.Ordinal);
        // The page's scripts and style sheets are not sent to the sign-in either. (Build-generated ones, such as the
        // scoped-CSS bundle, exist only in Development or a published build, so the test host answers them with 500.)
        var assets = Asset().Matches(page).Select(m => m.Groups[1].Value).ToList();
        Assert.Contains(assets, a => a.StartsWith("_framework/blazor.web", StringComparison.Ordinal));
        foreach (var asset in assets)
        {
            using var file = await client.GetAsync(new Uri("/" + asset, UriKind.Relative), Ct);
            Assert.True(file.StatusCode != HttpStatusCode.Redirect, $"{asset} redirects to the sign-in");
        }
    }

    [Fact]
    public async Task Member_signs_in_returns_to_the_page_asked_for_and_signs_out()
    {
        using var paperless = Paperless();
        await using var app = new KennyWebFactory(Settings, signedIn: false, paperless: paperless);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var signedIn = await SignInAsync(client, "erika", "richtig-123", "/?problem=UnknownScanner");

        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.Equal("/?problem=UnknownScanner", Target(signedIn));
        var cookie = Assert.Single(signedIn.Headers.GetValues("Set-Cookie"), c => c.StartsWith("kenny.session=", StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);

        var home = await client.GetStringAsync(new Uri("/", UriKind.Relative), Ct);
        Assert.Contains("Erika Muster", home, StringComparison.Ordinal);
        Assert.Contains("Sign out", home, StringComparison.Ordinal);

        using var signOut = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = Field(home, "__RequestVerificationToken") });
        using var signedOut = await client.PostAsync(new Uri("/sign-out", UriKind.Relative), signOut, Ct);
        Assert.Equal("/sign-in", signedOut.Headers.Location?.OriginalString);
        using var after = await client.GetAsync(new Uri("/", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, after.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_shows_the_problem_and_never_writes_the_password_back()
    {
        using var paperless = Paperless();
        await using var app = new KennyWebFactory(Settings, signedIn: false, paperless: paperless);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await SignInAsync(client, "erika", "falsch-geraten-77");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("Paperless did not accept this username and password.", html, StringComparison.Ordinal);
        Assert.Contains("value=\"erika\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("falsch-geraten-77", html, StringComparison.Ordinal);
        Assert.False(response.Headers.Contains("Set-Cookie") && response.Headers.GetValues("Set-Cookie").Any(c => c.StartsWith("kenny.session=", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task User_outside_the_group_is_told_so()
    {
        using var paperless = Paperless();
        await using var app = new KennyWebFactory(Settings, signedIn: false, paperless: paperless);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await SignInAsync(client, "max", "auch-richtig");

        Assert.Contains("not allowed to use Kenny", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://elsewhere.example/")]
    [InlineData("//elsewhere.example/")]
    [InlineData("/\\elsewhere.example/")]
    public async Task Sign_in_never_redirects_to_another_site(string returnUrl)
    {
        using var paperless = Paperless();
        await using var app = new KennyWebFactory(Settings, signedIn: false, paperless: paperless);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await SignInAsync(client, "erika", "richtig-123", returnUrl);

        Assert.Equal("/", Target(response));
    }

    static async Task<HttpResponseMessage> SignInAsync(HttpClient client, string username, string password, string? returnUrl = null)
    {
        var address = returnUrl is null ? "/sign-in" : "/sign-in?ReturnUrl=" + Uri.EscapeDataString(returnUrl);
        var page = await client.GetStringAsync(new Uri(address, UriKind.Relative), Ct);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Field(page, "__RequestVerificationToken"),
            ["_handler"] = Field(page, "_handler"),
            ["Form.Username"] = username,
            ["Form.Password"] = password,
        });
        return await client.PostAsync(new Uri(address, UriKind.Relative), form, Ct);
    }

    /// <summary>The redirect target on kenny itself; Blazor writes it as an absolute address on the same host.</summary>
    static string Target(HttpResponseMessage response)
    {
        var location = response.Headers.Location ?? throw new InvalidOperationException("No redirect.");
        if (!location.IsAbsoluteUri)
            return location.OriginalString;
        Assert.Equal("localhost", location.Host);
        return location.PathAndQuery;
    }

    static string Field(string html, string name)
    {
        var match = HiddenField().Matches(html).FirstOrDefault(m => m.Groups[1].Value == name);
        return WebUtility.HtmlDecode(match?.Groups[2].Value ?? throw new InvalidOperationException($"No field {name}."));
    }

    [GeneratedRegex("(?:src|href)=\"([^\"/][^\"]*\\.(?:js|css))\"")]
    private static partial Regex Asset();

    [GeneratedRegex("<input type=\"hidden\" name=\"([^\"]+)\" value=\"([^\"]*)\"")]
    private static partial Regex HiddenField();
}
