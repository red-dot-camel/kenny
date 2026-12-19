using Kenny.Core.Configuration;
using Kenny.Core.Jobs;
using Kenny.Core.Ocr;
using Kenny.Tests.Jobs;

namespace Kenny.Tests.Live;

/// <summary>
/// Paid requests against the real Mistral API, on a synthetic page of the fake scanner. They run only with
/// <c>KENNY_LIVE_MISTRAL=1</c> and the key in <c>~/.config/kenny/mistral_key</c>, so a normal test run costs nothing.
/// </summary>
public sealed class LiveMistralTests
{
    const string KeyFile = "~/.config/kenny/mistral_key";

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Mistral_ocr_reads_a_synthetic_page_and_the_cost_is_recorded()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("KENNY_LIVE_MISTRAL") == "1", "Paid; set KENNY_LIVE_MISTRAL=1 to run.");
        Assert.SkipUnless(File.Exists(MistralKey.Expand(KeyFile)), $"No key file at {KeyFile}.");
        Tools.SkipUnlessOcrToolsAreInstalled();
        await using var kenny = await new JobHarness(null, o =>
        {
            o.Ocr.Engine = OcrEngine.Compare;
            o.Ocr.TestDocumentsOnly = true;
            o.Mistral.KeyFile = KeyFile;
        }).StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        var output = TestContext.Current.TestOutputHelper;
        output?.WriteLine($"State {job.State}, text from {job.TextSource}, Mistral problem {job.MistralProblem?.ToString() ?? "none"}");
        output?.WriteLine($"Tesseract: {job.TesseractCharacters} characters in {job.TesseractMs} ms");
        output?.WriteLine($"Mistral: {job.MistralPages} pages, {job.MistralCharacters} characters in {job.MistralMs} ms, {job.CostMicroUsd / 1_000_000m} USD");
        Assert.Equal(JobState.Review, job.State);
        Assert.Null(job.MistralProblem);
        Assert.Equal(OcrEngine.Mistral, job.TextSource);
        var text = await File.ReadAllTextAsync(kenny.Folders.File(job.Id, JobFolders.MistralText), Ct);
        Assert.Contains("Testdokument", text, StringComparison.Ordinal);
        Assert.Contains("123,45", text, StringComparison.Ordinal);
        Assert.Equal(1, job.MistralPages);
    }
}
