using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace Kenny.Tests.Ocr;

/// <summary>A mocked Mistral API (WireMock.Net) with ready-made OCR answers.</summary>
public sealed class MistralMock : IDisposable
{
    public WireMockServer Server { get; } = WireMockServer.Start();

    public string Url => Server.Url + "/";

    public static string Answer(params string[] pages) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            pages = pages.Select((markdown, index) => new { index, markdown }),
            model = "mistral-ocr-test",
            usage_info = new { pages_processed = pages.Length, doc_size_bytes = 1000 },
        });

    /// <summary>Every OCR request gets this answer.</summary>
    public MistralMock Ocr(int status, string? body = null)
    {
        Server.Given(Request.Create().WithPath("/v1/ocr").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(status).WithHeader("Content-Type", "application/json").WithBody(body ?? "{}"));
        return this;
    }

    /// <summary>The first OCR request gets <paramref name="firstStatus"/>, later ones <paramref name="thenBody"/>.</summary>
    public MistralMock OcrFailingOnce(int firstStatus, string thenBody)
    {
        Server.Given(Request.Create().WithPath("/v1/ocr").UsingPost()).InScenario("once").WillSetStateTo("failed")
            .RespondWith(Response.Create().WithStatusCode(firstStatus));
        Server.Given(Request.Create().WithPath("/v1/ocr").UsingPost()).InScenario("once").WhenStateIs("failed")
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json").WithBody(thenBody));
        return this;
    }

    public int OcrRequests => Server.LogEntries.Count(e => e.RequestMessage?.Path == "/v1/ocr");

    public void Dispose() => Server.Stop();
}
