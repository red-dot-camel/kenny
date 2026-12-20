using Kenny.Core.Configuration;
using Kenny.Core.Jobs;
using Kenny.Core.Ocr;
using Kenny.Tests.Jobs;

namespace Kenny.Tests.Live;

/// <summary>
/// Paid requests against the real Mistral API (OCR and chat), on a synthetic page of the fake scanner and the synthetic example context. They run only with
/// <c>KENNY_LIVE_MISTRAL=1</c> and the key in <c>~/.config/kenny/mistral_key</c>, so a normal test run costs nothing.
/// </summary>
public sealed class LiveMistralTests
{
    const string KeyFile = "~/.config/kenny/mistral_key";
    static readonly System.Text.Json.JsonSerializerOptions Indented = new() { WriteIndented = true };

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Mistral_ocr_and_the_ai_step_work_on_a_synthetic_page()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("KENNY_LIVE_MISTRAL") == "1", "Paid; set KENNY_LIVE_MISTRAL=1 to run.");
        Assert.SkipUnless(File.Exists(HomePath.Expand(KeyFile)), $"No key file at {KeyFile}.");
        Tools.SkipUnlessOcrToolsAreInstalled();
        await using var kenny = await new JobHarness(null, o =>
        {
            o.Ocr.Engine = OcrEngine.Compare;
            o.Ocr.TestDocumentsOnly = true;
            o.Mistral.KeyFile = KeyFile;
            o.Context.File = System.IO.Path.Combine(AppContext.BaseDirectory, "examples", "context.example.json");
        }).StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        var output = TestContext.Current.TestOutputHelper;
        output?.WriteLine($"State {job.State}, text from {job.TextSource}, Mistral problem {job.MistralProblem?.ToString() ?? "none"}");
        output?.WriteLine($"Tesseract: {job.TesseractCharacters} characters in {job.TesseractMs} ms");
        output?.WriteLine($"Mistral: {job.MistralPages} pages, {job.MistralCharacters} characters in {job.MistralMs} ms, {job.CostMicroUsd / 1_000_000m} USD");
        Assert.Equal(JobState.Review, job.State);
        Assert.Null(job.MistralProblem);
        Assert.Equal(Kenny.Core.Documents.PageTextEngine.Mistral, job.TextSource);
        var text = await File.ReadAllTextAsync(kenny.Folders.File(job.Id, JobFolders.MistralText), Ct);
        Assert.Contains("Testdokument", text, StringComparison.Ordinal);
        Assert.Contains("123,45", text, StringComparison.Ordinal);
        Assert.Equal(1, job.MistralPages);

        // The AI step on the same page: counts and field names only, never the reply's content.
        var proposal = await kenny.Processor.ProposalAsync(job.Id, Ct);
        var report = new
        {
            job.AnalysisProblem,
            job.PromptVersion,
            job.ChatPromptTokens,
            job.ChatCompletionTokens,
            ChatSeconds = job.ChatMs / 1000.0,
            CostUsd = job.CostMicroUsd / 1_000_000m,
            proposal?.Review?.Status,
            Filled = proposal?.Review is { } r ? new[] { ("Date", r.Proposed.Date), ("Correspondent", r.Proposed.Correspondent), ("DocumentType", r.Proposed.DocumentType) }
                .Where(v => v.Item2 is not null).Select(v => v.Item1).Concat(r.Proposed.Fields.Select(f => f.Key)).ToList() : [],
            Grades = proposal?.Review?.Checks.GroupBy(c => c.Grade).ToDictionary(g => g.Key.ToString(), g => g.Count()),
            DecisionAsked = !string.IsNullOrWhiteSpace(proposal?.Reply.Decision),
            TitleLength = proposal?.Reply.Title.Length,
        };
        if (Environment.GetEnvironmentVariable("KENNY_LIVE_REPORT") is { Length: > 0 } file)
            await File.WriteAllTextAsync(file, System.Text.Json.JsonSerializer.Serialize(report, Indented), Ct);
        Assert.Null(job.AnalysisProblem);
        Assert.NotNull(proposal);
    }
}
