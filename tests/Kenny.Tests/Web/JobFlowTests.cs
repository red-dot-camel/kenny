using System.Net;
using System.Text.RegularExpressions;
using Kenny.Core.Jobs;
using Kenny.Tests.Escl;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Web;

public sealed partial class JobFlowTests
{
    static readonly Dictionary<string, string?> Settings = new()
    {
        ["Kenny:Paperless:Url"] = "http://paperless-dev-webserver-1:8000",
        ["Kenny:Ocr:TestDocumentsOnly"] = "true",
        ["Kenny:Scanners:0:Name"] = "Test scanner",
        ["Kenny:Scanners:0:Url"] = "http://fake-scanner",
    };

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Scan_button_starts_a_job_whose_page_is_served_as_an_image()
    {
        await using var scanner = new FakeScannerFactory();
        await using var app = new KennyWebFactory(Settings, scanner);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var home = await client.GetStringAsync(new Uri("/", UriKind.Relative), Ct);
        var token = AntiforgeryField().Match(home).Groups[1].Value;
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token),
            ["scanner"] = "Test scanner",
            ["preset"] = "page-by-page",
        });
        using var started = await client.PostAsync(new Uri("/jobs", UriKind.Relative), form, Ct);

        Assert.Equal(HttpStatusCode.Redirect, started.StatusCode);
        var jobPage = started.Headers.Location?.OriginalString ?? "";
        Assert.Matches("^/jobs/[0-9a-f]{32}$", jobPage);
        var job = await app.Services.GetRequiredService<JobStore>().GetAsync(jobPage["/jobs/".Length..], Ct);
        Assert.Equal(TestUser.Username, job?.User);

        using var image = await WaitForPageAsync(client, jobPage + "/pages/1");
        Assert.Equal("image/jpeg", image.Content.Headers.ContentType?.MediaType);
        Assert.Contains("no-store", image.Headers.CacheControl?.ToString() ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Review_page_shows_the_draft_for_editing_without_asking_paperless()
    {
        await using var scanner = new FakeScannerFactory();
        await using var app = new KennyWebFactory(Settings, scanner);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var id = JobFolders.NewId();
        var folders = app.Services.GetRequiredService<JobFolders>();
        folders.Create(id);
        await folders.WriteTextAsync(id, JobFolders.TesseractText, "Synthetischer Text", Ct);
        await folders.WriteTextAsync(id, JobFolders.AiReply,
            """{"titel":"Rechnung Musterfirma","datum":"2024-03-01","datumsbeleg":"vom 01.03.2024","korrespondent":"Musterfirma GmbH","partnerbeleg":"Musterfirma GmbH","typ":"Rechnung","typbeleg":"Rechnung","tags":[],"felder":[],"kurz":"Rechnung der Musterfirma.","unsicher":"","nicht_vorhanden":[],"entscheidung":""}""",
            Ct);
        await app.Services.GetRequiredService<JobStore>().AddAsync(new Job
        {
            Id = id,
            User = "tester",
            Scanner = "Test scanner",
            Preset = "page-by-page",
            State = JobState.Review,
            Pages = 1,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        }, Ct);
        await app.Services.GetRequiredService<ReviewDrafts>().SaveAsync(
            id,
            new ReviewDraft { Title = "Rechnung Stuhl", Date = "01.03.2024", Tags = { "Versicherung" } },
            Ct);

        var html = await client.GetStringAsync(new Uri($"/jobs/{id}", UriKind.Relative), Ct);

        Assert.Contains("value=\"Rechnung Stuhl\"", html, StringComparison.Ordinal);
        Assert.Contains("Versicherung", html, StringComparison.Ordinal);
        Assert.Contains(">Accept</button>", html, StringComparison.Ordinal);
        Assert.Contains("✓ Saved.", html, StringComparison.Ordinal);
        Assert.Contains("aria-invalid=\"true\"", html, StringComparison.Ordinal);
        Assert.Contains("href=\"#date\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"date-error\"", html, StringComparison.Ordinal);
        Assert.Contains("Checks held back:", html, StringComparison.Ordinal);
        Assert.Contains("2024-03-01", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Held back by the checks", html, StringComparison.Ordinal);
        // The review no longer reads Paperless's catalog (decision 24), so a missing token is not its concern.
        Assert.DoesNotContain("No Paperless API token", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Review_shows_the_document_with_its_pages_and_texts_beside_the_form()
    {
        await using var scanner = new FakeScannerFactory();
        await using var app = new KennyWebFactory(Settings, scanner);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var id = JobFolders.NewId();
        var folders = app.Services.GetRequiredService<JobFolders>();
        folders.Create(id);
        await folders.WriteTextAsync(id, JobFolders.PagesJson,
            """[{"Number":1,"SkewAngle":0,"Deskewed":false,"DarkShare":0.04,"Blank":false},{"Number":2,"SkewAngle":1.5,"Deskewed":true,"DarkShare":0.03,"Blank":false}]""", Ct);
        await folders.WritePageAsync(id, 1, [1], "image/jpeg", Ct);
        await folders.WritePageAsync(id, 2, [2], "image/jpeg", Ct);
        await folders.WriteTextAsync(id, JobFolders.TesseractText, "Synthetischer Text", Ct);
        await app.Services.GetRequiredService<JobStore>().AddAsync(new Job
        {
            Id = id,
            User = "tester",
            Scanner = "Test scanner",
            Preset = "page-by-page",
            State = JobState.Review,
            Pages = 2,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        }, Ct);

        var html = await client.GetStringAsync(new Uri($"/jobs/{id}", UriKind.Relative), Ct);

        Assert.Contains("aria-label=\"Document\"", html, StringComparison.Ordinal);
        Assert.Contains("Page 1 of 2", html, StringComparison.Ordinal);
        Assert.Contains($"jobs/{id}/enhanced/2", html, StringComparison.Ordinal);
        Assert.Contains(">Tesseract text", html, StringComparison.Ordinal);
        // Without Mistral's text or an AI proposal, their tabs are left out rather than shown empty.
        Assert.DoesNotContain(">Mistral text", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">AI checks", html, StringComparison.Ordinal);
        Assert.Contains(">Accept</button>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Job_start_without_antiforgery_token_is_refused()
    {
        await using var scanner = new FakeScannerFactory();
        await using var app = new KennyWebFactory(Settings, scanner);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["scanner"] = "Test scanner", ["preset"] = "page-by-page" });

        using var response = await client.PostAsync(new Uri("/jobs", UriKind.Relative), form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_scanner_returns_to_the_home_page_with_the_problem()
    {
        await using var scanner = new FakeScannerFactory();
        await using var app = new KennyWebFactory(Settings, scanner);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var home = await client.GetStringAsync(new Uri("/", UriKind.Relative), Ct);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(AntiforgeryField().Match(home).Groups[1].Value),
            ["scanner"] = "Gone scanner",
            ["preset"] = "page-by-page",
        });

        using var response = await client.PostAsync(new Uri("/jobs", UriKind.Relative), form, Ct);

        Assert.Equal("/?problem=UnknownScanner", response.Headers.Location?.OriginalString);
        var html = await client.GetStringAsync(response.Headers.Location, Ct);
        Assert.Contains("This scanner is no longer configured.", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/jobs/not-a-job/pages/1")]
    [InlineData("/jobs/0123456789abcdef0123456789abcdef/pages/1")]
    [InlineData("/jobs/0123456789abcdef0123456789abcdef/enhanced/1")]
    [InlineData("/jobs/0123456789abcdef0123456789abcdef/document.pdf")]
    [InlineData("/jobs/..%2F..%2Fetc/document.pdf")]
    public async Task Page_image_of_an_unknown_job_is_not_found(string path)
    {
        await using var app = new KennyWebFactory(Settings);
        using var client = app.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    static async Task<HttpResponseMessage> WaitForPageAsync(HttpClient client, string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
            if (response.StatusCode == HttpStatusCode.OK || DateTime.UtcNow > deadline)
                return response;
            response.Dispose();
            await Task.Delay(50, Ct);
        }
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryField();
}
