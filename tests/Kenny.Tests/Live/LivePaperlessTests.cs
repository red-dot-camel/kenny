using Kenny.Core.Configuration;
using Kenny.Core.Jobs;
using Kenny.Tests.Jobs;

namespace Kenny.Tests.Live;

/// <summary>
/// The upload against the development Paperless (<c>https://dev.paperless.home.arpa</c>), with the token of the user
/// <c>kenny</c> in <c>~/.config/kenny/paperless_token</c>. Runs only with <c>KENNY_LIVE_PAPERLESS=1</c>. Free: the page
/// comes from the fake scanner and Tesseract, nothing goes to Mistral. It leaves one synthetic test document, the
/// correspondent <c>kenny Testfirma</c> and the tag <c>kenny-Test</c> in the development Paperless; the output names the
/// document ID. Output: IDs, states and counts, nothing from the archive.
/// </summary>
public sealed class LivePaperlessTests
{
    const string Url = "https://dev.paperless.home.arpa";
    const string TokenFile = "~/.config/kenny/paperless_token";

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Synthetic_page_is_uploaded_finished_and_verified_in_the_development_paperless()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("KENNY_LIVE_PAPERLESS") == "1", "Writes to the development Paperless; set KENNY_LIVE_PAPERLESS=1 to run.");
        Assert.SkipUnless(File.Exists(HomePath.Expand(TokenFile)), $"No token file at {TokenFile}.");
        Tools.SkipUnlessOcrToolsAreInstalled();
        await using var kenny = await new JobHarness(null, o =>
        {
            o.Ocr.Engine = OcrEngine.Tesseract;
            o.Paperless.Url = Url;
            o.Paperless.HostHeader = "";
            o.Paperless.TokenFile = TokenFile;
            o.Paperless.TestTargets.Add(Url);
        }).StartAsync();
        var job = await kenny.ScanAndProcessAsync();
        Assert.Equal(JobState.Review, job.State);

        var stamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        // Mistral's text is stood in for by a synthetic one, to check that Paperless takes it as content.
        await kenny.Folders.WriteTextAsync(job.Id, JobFolders.MistralText, $"Synthetischer Testtext von kenny ({stamp}) mit Umlauten: äöüß", Ct);
        await kenny.Drafts.SaveAsync(job.Id, new ReviewDraft
        {
            Title = $"kenny Testupload {stamp}",
            Date = "2026-12-19",
            Correspondent = "kenny Testfirma",
            DocumentType = "Sonstiges",
            Tags = { "kenny-Test" },
            Summary = "Synthetisches Testdokument von kenny; kann gelöscht werden.",
            FullText = OcrEngine.Mistral,
        }, Ct);

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.UploadAsync(job.Id, Ct));
        var done = await kenny.WaitForUploadAsync(job.Id, TimeSpan.FromMinutes(3));

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"State {done.State}, problem {done.UploadProblem?.ToString() ?? "none"} {done.UploadDetail}, " +
            $"document {done.PaperlessDocumentId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}, already there {done.AlreadyInPaperless}");
        Assert.Equal(JobState.Done, done.State);
        Assert.NotNull(done.PaperlessDocumentId);
    }
}
