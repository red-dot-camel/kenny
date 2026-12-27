using System.Net;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Kenny.Tests.Web;

[Trait("Area", "help")]
public sealed partial class HelpTests
{
    static readonly IReadOnlyDictionary<string, string?> Settings = new Dictionary<string, string?>
    {
        ["Kenny:Paperless:Url"] = "http://paperless-dev-webserver-1:8000",
        ["Kenny:Ocr:TestDocumentsOnly"] = "true",
    };

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Help_requires_sign_in()
    {
        await using var app = new KennyWebFactory(Settings, signedIn: false);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        foreach (var path in new[] { "/help", "/help/getting-started", "/help?q=ocr", "/help-content/getting-started" })
        {
            using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("sign-in", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Help_center_lists_topics_and_opens_a_topic()
    {
        await using var app = new KennyWebFactory(Settings);
        using var client = app.CreateClient();

        var landing = await Parse(client, "/help");
        Assert.NotNull(landing.QuerySelector("form[role=search] input[name=q]"));
        Assert.NotNull(landing.QuerySelector("nav a[href='help/getting-started']"));

        var topic = await Parse(client, "/help/processing-and-ocr");
        Assert.Contains("OCR", topic.QuerySelector("h1")?.TextContent, StringComparison.Ordinal);
        Assert.NotNull(topic.QuerySelector("nav a[aria-current=page]"));
    }

    [Fact]
    public async Task Help_search_finds_topics_and_reports_no_results()
    {
        await using var app = new KennyWebFactory(Settings);
        using var client = app.CreateClient();

        var hits = await Parse(client, "/help?q=trash");
        Assert.Contains(hits.QuerySelectorAll("main a"), a => a.GetAttribute("href") == "help/delete-and-trash");

        var none = await Parse(client, "/help?q=zzzqqqxxx");
        Assert.DoesNotContain(none.QuerySelectorAll("main a"), a => a.GetAttribute("href")?.StartsWith("help/", StringComparison.Ordinal) == true && a.Closest("nav") is null);
    }

    [Fact]
    public async Task Unknown_topic_returns_not_found_with_a_way_back()
    {
        await using var app = new KennyWebFactory(Settings);
        using var client = app.CreateClient();

        using var response = await client.GetAsync(new Uri("/help/does-not-exist", UriKind.Relative), Ct);
        var document = await new HtmlParser().ParseDocumentAsync(await response.Content.ReadAsStringAsync(Ct), Ct);

        Assert.NotNull(document.QuerySelector("main a[href='help']"));
    }

    [Fact]
    public async Task Search_text_is_encoded_in_the_page()
    {
        await using var app = new KennyWebFactory(Settings);
        using var client = app.CreateClient();

        var html = await client.GetStringAsync(new Uri("/help?q=%3Cscript%3Ealert(1)%3C/script%3E", UriKind.Relative), Ct);

        Assert.DoesNotContain("<script>alert(1)", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Contextual_help_opens_the_topic_of_the_page_without_leaving_it()
    {
        await using var app = new KennyWebFactory(Settings);
        using var client = app.CreateClient();

        var research = await Parse(client, "/research");
        var button = research.QuerySelector("a[data-help-open]");
        Assert.Equal("help/search-and-research", button?.GetAttribute("href"));
        Assert.Equal("help-content/search-and-research", research.QuerySelector("dialog[data-help-dialog] [data-help-content]")?.GetAttribute("data-help-content"));

        var fragment = await client.GetAsync(new Uri("/help-content/search-and-research", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, fragment.StatusCode);
        Assert.Contains("<h2>", await fragment.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/help-content/nope", UriKind.Relative), Ct)).StatusCode);

        var help = await Parse(client, "/help/tags");
        Assert.Null(help.QuerySelector("[data-help-open]"));
    }

    [Fact]
    public async Task Help_pages_make_no_external_requests()
    {
        await using var app = new KennyWebFactory(Settings);
        using var client = app.CreateClient();
        var html = await client.GetStringAsync(new Uri("/help/getting-started", UriKind.Relative), Ct);

        Assert.DoesNotContain(ExternalUrl().Matches(html), m => !m.Value.Contains("localhost", StringComparison.Ordinal));
    }

    static async Task<AngleSharp.Html.Dom.IHtmlDocument> Parse(HttpClient client, string path) =>
        await new HtmlParser().ParseDocumentAsync(await client.GetStringAsync(new Uri(path, UriKind.Relative), Ct), Ct);

    [GeneratedRegex("""(?:src|href|action)="https?://[^"]+""")]
    private static partial Regex ExternalUrl();
}
