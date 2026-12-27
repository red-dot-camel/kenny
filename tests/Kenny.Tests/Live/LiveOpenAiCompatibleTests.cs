using System.Text.Json;
using Kenny.Core.Configuration;
using Kenny.Tests.Jobs;

namespace Kenny.Tests.Live;

/// <summary>Synthetic prompt/JSON-schema checks for an explicitly enabled local OpenAI-compatible model.</summary>
[Trait("Run", "Manual")]
public sealed class LiveOpenAiCompatibleTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Small_local_model_set_returns_valid_metadata_json()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("KENNY_LIVE_OPENAI_COMPATIBLE") == "1",
            "Set KENNY_LIVE_OPENAI_COMPATIBLE=1 to run.");
        var endpoint = Environment.GetEnvironmentVariable("KENNY_OPENAI_COMPATIBLE_URL");
        Assert.False(string.IsNullOrWhiteSpace(endpoint), "Set KENNY_OPENAI_COMPATIBLE_URL to a local /v1/ endpoint.");
        Assert.True(AiProvider.IsLocalEndpoint(endpoint!), "The live evaluation accepts only a loopback or .local endpoint.");
        var model = Environment.GetEnvironmentVariable("KENNY_OPENAI_COMPATIBLE_MODEL");
        Assert.False(string.IsNullOrWhiteSpace(model), "Set KENNY_OPENAI_COMPATIBLE_MODEL.");

        await using var kenny = new JobHarness(null, options =>
        {
            options.Ai.Provider = AiProvider.OpenAiCompatible;
            options.Ai.Url = endpoint!;
            options.Ai.Model = model!;
            options.Ai.KeyFile = Environment.GetEnvironmentVariable("KENNY_OPENAI_COMPATIBLE_KEY_FILE") ?? "";
            options.Ai.DailyLimitUsd = 0;
            options.Ai.SupportsTemperature = Environment.GetEnvironmentVariable("KENNY_OPENAI_COMPATIBLE_TEMPERATURE") != "0";
            options.Ai.SupportsJsonObject = Environment.GetEnvironmentVariable("KENNY_OPENAI_COMPATIBLE_JSON_OBJECT") != "0";
            options.Ai.SupportsReasoningEffort = Environment.GetEnvironmentVariable("KENNY_OPENAI_COMPATIBLE_REASONING") != "0";
            options.Ai.Embeddings.Provider = AiProvider.None;
            options.Context.File = JobHarness.ParityContext;
        });
        await kenny.PrepareAsync();

        var cases = new[]
        {
            "Musterfirma GmbH\nRechnung 2026-118 vom 04.03.2026\nWartung der Heizung, Betrag 845,20 EUR",
            "Stadt Musterstadt, Jugendamt\nBescheid zum Kindergartenbeitrag vom 01.08.2025\nMonatlicher Beitrag 180,00 EUR",
            "Stadtwerke Musterstadt\nJahresabrechnung Strom 2025\nVerbrauch 2.550 kWh, Betrag 892,50 EUR",
        };
        var succeeded = 0;
        foreach (var ocr in cases)
        {
            var result = await kenny.Analyzer.AnalyseAsync("local-evaluation", ocr, Ct);
            Assert.Null(result.Problem);
            var reply = JsonDocument.Parse(result.ReplyJson!).RootElement;
            Assert.False(string.IsNullOrWhiteSpace(reply.GetProperty("titel").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(reply.GetProperty("kurz").GetString()));
            succeeded++;
        }

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Validated {succeeded} synthetic metadata replies; the evaluation stores no prompt or reply report.");
    }
}
