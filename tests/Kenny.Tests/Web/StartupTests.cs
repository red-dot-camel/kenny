using System.Net;
using AngleSharp.Html.Parser;
using Kenny.Tests.Escl;
using Microsoft.Extensions.Options;

namespace Kenny.Tests.Web;

public sealed class StartupTests
{
    static readonly Dictionary<string, string?> Prototype = new()
    {
        ["Kenny:Paperless:Url"] = "http://paperless-dev-webserver-1:8000",
        ["Kenny:Ocr:Engine"] = "Compare",
        ["Kenny:Ocr:TestDocumentsOnly"] = "true",
    };

    [Fact]
    public async Task Health_endpoint_answers()
    {
        await using var app = new KennyWebFactory(Prototype);
        using var client = app.CreateClient();

        using var response = await client.GetAsync(new Uri("/healthz", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public void Kenny_refuses_to_start_with_mistral_ocr_before_retention_is_confirmed()
    {
        var settings = new Dictionary<string, string?>(Prototype) { ["Kenny:Ocr:Engine"] = "Mistral" };
        using var app = new KennyWebFactory(settings);

        var ex = Assert.Throws<OptionsValidationException>(() => app.CreateClient());

        Assert.Contains(ex.Failures, f => f.Contains("MistralRetentionConfirmed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Home_page_shows_the_presets_of_the_fake_scanner()
    {
        await using var scanner = new FakeScannerFactory(new Dictionary<string, string?> { ["Platen"] = "false" });
        var settings = new Dictionary<string, string?>(Prototype)
        {
            ["Kenny:Scanners:0:Name"] = "Test scanner",
            ["Kenny:Scanners:0:Url"] = "http://fake-scanner",
        };
        await using var app = new KennyWebFactory(settings, scanner);
        using var client = app.CreateClient();

        var html = await client.GetStringAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.DoesNotContain("Prototype – scan test documents only", html, StringComparison.Ordinal);
        Assert.Contains("img/scan-paper", html, StringComparison.Ordinal);
        Assert.Contains("img/upload-pdfs", html, StringComparison.Ordinal);
        Assert.Contains("Kenny Fake Scanner", html, StringComparison.Ordinal);
        Assert.Contains("This scanner has no glass.", html, StringComparison.Ordinal);
        Assert.Contains("Scan from feeder (one-sided)", html, StringComparison.Ordinal);
        Assert.Contains("Scan from feeder (two-sided)", html, StringComparison.Ordinal);
        Assert.Contains("Scan options", html, StringComparison.Ordinal);
        var document = await new HtmlParser().ParseDocumentAsync(html, TestContext.Current.CancellationToken);
        foreach (var name in new[] { "scan-paper", "upload-pdfs" })
        {
            var image = Assert.Single(document.QuerySelectorAll($"img[src*='{name}']"));
            var source = Assert.IsType<string>(image.GetAttribute("src"));
            using var response = await client.GetAsync(new Uri("/" + source, UriKind.Relative), TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("image/webp", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task Home_page_reports_an_unreachable_scanner()
    {
        var settings = new Dictionary<string, string?>(Prototype)
        {
            ["Kenny:Scanners:0:Name"] = "Gone",
            ["Kenny:Scanners:0:Url"] = "http://127.0.0.1:9",
        };
        await using var app = new KennyWebFactory(settings);
        using var client = app.CreateClient();

        var html = await client.GetStringAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Contains("Scanner not reachable.", html, StringComparison.Ordinal);
        Assert.Contains("Can't reach the scanner", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Home_selects_the_only_supported_preset_without_showing_feeder_state_for_glass()
    {
        await using var scanner = new FakeScannerFactory(new Dictionary<string, string?>
        {
            ["Adf"] = "false",
            ["AdfState"] = "ScannerAdfEmpty",
        });
        var settings = new Dictionary<string, string?>(Prototype)
        {
            ["Kenny:Scanners:0:Name"] = "Test scanner",
            ["Kenny:Scanners:0:Url"] = "http://fake-scanner",
        };
        await using var app = new KennyWebFactory(settings, scanner);
        using var client = app.CreateClient();

        var html = await client.GetStringAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);

        var quickAction = html.IndexOf("Scan from glass", StringComparison.Ordinal);
        var options = html.IndexOf("Scan options", StringComparison.Ordinal);
        Assert.True(quickAction >= 0 && options > quickAction);
        Assert.DoesNotContain("feeder empty", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("This scanner has no duplex feeder.", html, StringComparison.Ordinal);
        Assert.Contains("This scanner has no single-sided feeder.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Home_offers_glass_and_one_sided_feeder_for_a_simplex_scanner()
    {
        await using var scanner = new FakeScannerFactory(new Dictionary<string, string?> { ["Duplex"] = "false" });
        var settings = new Dictionary<string, string?>(Prototype)
        {
            ["Kenny:Scanners:0:Name"] = "Test scanner",
            ["Kenny:Scanners:0:Url"] = "http://fake-scanner",
        };
        await using var app = new KennyWebFactory(settings, scanner);
        using var client = app.CreateClient();

        var html = await client.GetStringAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Contains("Glass - page by page", html, StringComparison.Ordinal);
        Assert.Contains("Scan from glass", html, StringComparison.Ordinal);
        Assert.Contains("Feeder - one-sided", html, StringComparison.Ordinal);
        Assert.Contains("Scan from feeder (one-sided)", html, StringComparison.Ordinal);
        Assert.Contains("Feeder - two-sided", html, StringComparison.Ordinal);
        Assert.Contains("This scanner has no duplex feeder.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Scan from feeder (two-sided)", html, StringComparison.Ordinal);
    }
}
