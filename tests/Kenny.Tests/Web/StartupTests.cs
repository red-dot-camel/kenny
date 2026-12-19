using System.Net;
using Kenny.Tests.Escl;
using Microsoft.Extensions.Options;

namespace Kenny.Tests.Web;

public sealed class StartupTests
{
    static readonly Dictionary<string, string?> Prototype = new()
    {
        ["Kenny:Paperless:Url"] = "http://paperless-dev-webserver-1:8000",
        ["Kenny:Paperless:TestTargets:0"] = "http://paperless-dev-webserver-1:8000",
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
    public async Task Home_page_shows_the_prototype_banner_and_the_presets_of_the_fake_scanner()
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

        Assert.Contains("Prototype – scan test documents only", html, StringComparison.Ordinal);
        Assert.Contains("kenny Fake Scanner", html, StringComparison.Ordinal);
        Assert.Contains("This scanner has no glass.", html, StringComparison.Ordinal);
        Assert.Contains(">Scan</button>", html, StringComparison.Ordinal);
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
    }
}
