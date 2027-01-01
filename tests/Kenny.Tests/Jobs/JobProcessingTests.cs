using System.Text.Json;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Documents;
using Kenny.Core.Imaging;
using Kenny.Core.Jobs;
using Kenny.Core.Ocr;
using Kenny.Core.Settings;
using Kenny.FakeScanner;
using Kenny.Tests.Ocr;
using Microsoft.EntityFrameworkCore;
using WireMock;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Types;
using WireMock.Util;

namespace Kenny.Tests.Jobs;

public sealed class JobProcessingTests
{
    const int OcrFixtureResolution = 200;

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static void UseSmallerOcrPages(KennyOptions options)
    {
        foreach (var preset in options.Presets)
            preset.Resolution = OcrFixtureResolution;
    }

    internal static JobHarness Compare(MistralMock mistral, decimal dailyLimit = 5m, params (string, string)[] scanner) =>
        new(null, o =>
        {
            UseSmallerOcrPages(o);
            o.Ocr.Engine = OcrEngine.Compare;
            o.Ocr.TestDocumentsOnly = true;
            o.Mistral.Url = mistral.Url;
            o.Mistral.DailyLimitUsd = dailyLimit;
            o.Context.File = JobHarness.ParityContext;
        }, scanner);

    [Fact]
    public async Task Tesseract_only_produces_the_pdf_and_text_for_review()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        await using var kenny = await new JobHarness().StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        Assert.Equal(JobState.Review, job.State);
        Assert.Equal(PageTextEngine.Tesseract, job.TextSource);
        Assert.Null(job.MistralProblem);
        Assert.True(kenny.Folders.Exists(job.Id, JobFolders.DocumentPdf));
        Assert.True(kenny.Folders.Exists(job.Id, JobFolders.EnhancedPage(1)));
        var text = await File.ReadAllTextAsync(kenny.Folders.File(job.Id, JobFolders.TesseractText), Ct);
        Assert.Contains("Testdokument", text, StringComparison.Ordinal);
        Assert.Equal(text.Length, job.TesseractCharacters);
        Assert.Equal(0, job.CostMicroUsd);
    }

    [Fact]
    public async Task No_ai_mode_reaches_manual_review_without_remote_ocr_or_a_proposal()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        using var mistral = new MistralMock().Ocr(200, MistralMock.Answer("Synthetic text"));
        await using var kenny = await new JobHarness(null, options =>
        {
            UseSmallerOcrPages(options);
            options.Ai.Provider = AiProvider.None;
            options.Ai.KeyFile = "";
            options.Ocr.Provider = OcrEngine.Compare;
            options.Ocr.TestDocumentsOnly = true;
            options.Ocr.Url = mistral.Url;
        }).StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        Assert.Equal(JobState.Review, job.State);
        Assert.Equal(PageTextEngine.Tesseract, job.TextSource);
        Assert.Equal(0, mistral.OcrRequests);
        Assert.Equal(0, job.CostMicroUsd);
        Assert.Equal(AnalysisProblem.Disabled, job.AnalysisProblem);
        Assert.Null(job.PromptVersion);
        Assert.False(kenny.Folders.Exists(job.Id, JobFolders.AiReply));
        Assert.False(kenny.Folders.Exists(job.Id, JobFolders.AiTagReply));
        Assert.Null(await kenny.Processor.ProposalAsync(job.Id, Ct));
        var draft = await kenny.Drafts.GetOrCreateAsync(job.Id, Ct);
        Assert.Equal("", draft.Title);
        Assert.Empty(draft.Tags);
        Assert.Empty(draft.OfferedTags ?? []);
    }

    [Fact]
    public async Task Switching_to_no_ai_during_remote_ocr_lets_ocr_finish_but_skips_chat()
    {
        using var mistral = new MistralMock().Chat((200, MistralMock.ChatAnswer(MistralMock.ValidReply)));
        var receivedOcr = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOcr = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = Ct;
        mistral.Server.Given(Request.Create().WithPath("/v1/ocr").UsingPost())
            .RespondWith(Response.Create().WithCallback(async _ =>
            {
                receivedOcr.TrySetResult();
                await releaseOcr.Task.WaitAsync(cancellationToken);
                var response = new ResponseMessage
                {
                    StatusCode = 200,
                    BodyData = new BodyData { BodyAsString = MistralMock.Answer("Synthetic text"), DetectedBodyType = BodyType.String },
                    BodyDestination = BodyDestinationFormat.String,
                };
                response.AddHeader("Content-Type", "application/json");
                return response;
            }));
        await using var kenny = Compare(mistral);
        var id = await SeedLocalOcrCheckpointAsync(kenny);
        var processing = kenny.Processor.ProcessAsync(id, Ct);
        try
        {
            var first = await Task.WhenAny(receivedOcr.Task, processing).WaitAsync(TimeSpan.FromSeconds(15), Ct);
            if (first == processing)
            {
                var early = await kenny.Store.GetAsync(id, Ct);
                Assert.Fail($"Processing ended before remote OCR: {early?.State}, {early?.ProcessingProblem}, {early?.OcrProblem}.");
            }
            var result = await kenny.GetRequired<SettingsStore>().SaveAiAsync(new(AiProvider.None, null, null), "tester",
                () => null, Ct);
            Assert.Null(result);
        }
        finally
        {
            releaseOcr.TrySetResult();
        }

        await processing;
        var job = Assert.IsType<Job>(await kenny.Store.GetAsync(id, Ct));
        Assert.Equal(JobState.Review, job.State);
        Assert.Equal(PageTextEngine.Mistral, job.TextSource);
        Assert.Equal(1, mistral.OcrRequests);
        Assert.Equal(AnalysisProblem.Disabled, job.AnalysisProblem);
        Assert.Empty(mistral.ChatRequests);
    }

    [Fact]
    public async Task Cancelled_processing_remains_retryable_if_access_is_revoked_before_discard()
    {
        using var mistral = new MistralMock();
        var receivedOcr = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOcr = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = Ct;
        mistral.Server.Given(Request.Create().WithPath("/v1/ocr").UsingPost())
            .RespondWith(Response.Create().WithCallback(async _ =>
            {
                receivedOcr.TrySetResult();
                await releaseOcr.Task.WaitAsync(cancellationToken);
                var response = new ResponseMessage
                {
                    StatusCode = 200,
                    BodyData = new BodyData { BodyAsString = MistralMock.Answer("Synthetic text"), DetectedBodyType = BodyType.String },
                    BodyDestination = BodyDestinationFormat.String,
                };
                response.AddHeader("Content-Type", "application/json");
                return response;
            }));
        await using var kenny = Compare(mistral);
        var id = await SeedLocalOcrCheckpointAsync(kenny);
        await kenny.StartAsync();
        var releaseDraft = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await receivedOcr.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate = kenny.Drafts.WithDraftGateAsync(id, async () =>
            {
                held.TrySetResult();
                await releaseDraft.Task.WaitAsync(Ct);
                return true;
            }, Ct);
            await held.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            var caller = await kenny.TestUserAsync();
            var cancel = kenny.Runner.CancelForAsync(id, caller, kenny.GetRequired<JobAccess>(), Ct);
            var stopped = await kenny.WaitForJobAsync(id, job => job.State != JobState.Processing, TimeSpan.FromSeconds(15));
            Assert.Equal(JobState.Failed, stopped.State);
            Assert.Equal(ProcessingProblem.Interrupted, stopped.ProcessingProblem);
            await using (var db = kenny.Database())
                await db.Accounts.Where(account => account.Id == caller.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(account => account.SecurityStamp, "revoked"), Ct);
            releaseDraft.TrySetResult();
            await gate;
            Assert.Equal(JobCommandResult.NotFound, await cancel.WaitAsync(TimeSpan.FromSeconds(15), Ct));
            Assert.True(kenny.Folders.Exists(id, JobFolders.DocumentPdf));
            Assert.Equal(JobState.Failed, (await kenny.Store.GetAsync(id, Ct))?.State);
        }
        finally
        {
            releaseDraft.TrySetResult();
            releaseOcr.TrySetResult();
        }
    }

    [Fact]
    [Extended("one more real-OCR run; the AI and OCR fallback branches are Full coverage")]
    public async Task Failing_mistral_falls_back_to_tesseract()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        using var mistral = new MistralMock().Ocr(500);
        await using var kenny = await Compare(mistral).StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        Assert.Equal(JobState.Review, job.State);
        Assert.Equal(PageTextEngine.Tesseract, job.TextSource);
        Assert.Equal(MistralOcrProblem.ServerError, job.MistralProblem);
        Assert.Equal(0, job.CostMicroUsd);
    }

    [Fact]
    [Extended("remote OCR admission after completed local OCR; SpendingTests covers the cost guard independently")]
    public async Task Daily_limit_skips_mistral_without_a_request()
    {
        using var mistral = new MistralMock().Ocr(200, MistralMock.Answer("Text"));
        await using var kenny = Compare(mistral, dailyLimit: 0.003m);
        var id = await SeedLocalOcrCheckpointAsync(kenny);

        await kenny.Processor.ProcessAsync(id, Ct);

        var job = Assert.IsType<Job>(await kenny.Store.GetAsync(id, Ct));
        Assert.Equal(JobState.Review, job.State);
        Assert.Equal(MistralOcrProblem.DailyLimit, job.MistralProblem);
        Assert.Equal(PageTextEngine.Tesseract, job.TextSource);
        Assert.Equal(0, mistral.OcrRequests);
    }

    static async Task<string> SeedLocalOcrCheckpointAsync(JobHarness kenny)
    {
        await kenny.PrepareAsync();
        var id = JobFolders.NewId();
        kenny.Folders.Create(id);
        const string text = "Local synthetic text";
        await kenny.Folders.WritePageAsync(id, 1, FakePages.Jpeg(1, 150, "RGB24"), "image/jpeg", Ct);
        await kenny.Folders.WriteAsync(id, JobFolders.PagesJson,
            JsonSerializer.SerializeToUtf8Bytes(new[] { new EnhancedPage(1, 0, false, 0.02, false) }), Ct);
        await kenny.Folders.WriteAsync(id, JobFolders.DocumentPdf, JobHarness.SyntheticPdf("remote-ocr"), Ct);
        await kenny.Folders.WriteTextAsync(id, JobFolders.TesseractText, text, Ct);
        await kenny.Folders.WriteAsync(id, JobFolders.TesseractPagesJson,
            JsonSerializer.SerializeToUtf8Bytes(new[] { new OcrPage(1, 1, text) }), Ct);
        await kenny.Store.AddAsync(new Job
        {
            Id = id,
            User = "tester",
            Scanner = JobHarness.ScannerName,
            Preset = JobHarness.PageByPage,
            State = JobState.Processing,
            Pages = 1,
            TextSource = PageTextEngine.Tesseract,
            TesseractCharacters = text.Length,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        }, Ct);
        return id;
    }

    [Fact]
    public async Task Processing_interrupted_by_a_restart_resumes()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var job = new Job
        {
            Id = JobFolders.NewId(),
            User = "tester",
            Scanner = JobHarness.ScannerName,
            Preset = JobHarness.PageByPage,
            State = JobState.Processing,
            Step = ProcessingStep.Tesseract,
            Pages = 1,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        };
        kenny.Folders.Create(job.Id);
        var page = FakePages.Jpeg(1, OcrFixtureResolution, "RGB24");
        await kenny.Folders.WritePageAsync(job.Id, 1, page, "image/jpeg", Ct);
        await kenny.Folders.WriteAsync(job.Id, JobFolders.EnhancedPage(1), page, Ct);
        await kenny.Folders.WriteAsync(job.Id, JobFolders.PagesJson,
            JsonSerializer.SerializeToUtf8Bytes(new[] { new EnhancedPage(1, 0, false, 0.02, false) }), Ct);
        await kenny.Store.AddAsync(job, Ct);

        await kenny.StartAsync();

        Assert.Equal(JobState.Review, (await kenny.WaitForProcessingAsync(job.Id)).State);
        Assert.Equal(page, await File.ReadAllBytesAsync(kenny.Folders.File(job.Id, JobFolders.EnhancedPage(1)), Ct));
        Assert.Contains("Testdokument", await File.ReadAllTextAsync(kenny.Folders.File(job.Id, JobFolders.TesseractText), Ct),
            StringComparison.Ordinal);
    }
}
