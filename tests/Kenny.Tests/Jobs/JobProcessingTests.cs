using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Jobs;
using Kenny.Core.Ocr;
using Kenny.Tests.Ocr;

namespace Kenny.Tests.Jobs;

public sealed class JobProcessingTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static JobHarness Compare(MistralMock mistral, decimal dailyLimit = 5m, params (string, string)[] scanner) =>
        new(null, o =>
        {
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
        Assert.Equal(OcrEngine.Tesseract, job.TextSource);
        Assert.Null(job.MistralProblem);
        Assert.True(kenny.Folders.Exists(job.Id, JobFolders.DocumentPdf));
        Assert.True(kenny.Folders.Exists(job.Id, JobFolders.EnhancedPage(1)));
        var text = await File.ReadAllTextAsync(kenny.Folders.File(job.Id, JobFolders.TesseractText), Ct);
        Assert.Contains("Testdokument", text, StringComparison.Ordinal);
        Assert.Equal(text.Length, job.TesseractCharacters);
        Assert.Equal(0, job.CostMicroUsd);
    }

    [Fact]
    public async Task Compare_feeds_mistral_text_to_the_ai_and_records_the_cost()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        using var mistral = new MistralMock().Ocr(200, MistralMock.Answer("# Synthetisches Testdokument"));
        await using var kenny = await Compare(mistral).StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        Assert.Equal(JobState.Review, job.State);
        Assert.Equal(OcrEngine.Mistral, job.TextSource);
        Assert.Equal(1, job.MistralPages);
        Assert.Equal(4000, job.CostMicroUsd);
        Assert.Equal("# Synthetisches Testdokument", await File.ReadAllTextAsync(kenny.Folders.File(job.Id, JobFolders.MistralText), Ct));
        Assert.Equal(0.004m, (await kenny.Spending.SummaryAsync(Ct)).TodayUsd);
    }

    [Fact]
    public async Task Metadata_proposal_is_stored_with_its_prompt_version_and_cost()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        using var mistral = new MistralMock()
            .Ocr(200, MistralMock.Answer("# Synthetisches Testdokument"))
            .Chat((200, MistralMock.ChatAnswer(MistralMock.ValidReply)));
        await using var kenny = await Compare(mistral).StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        Assert.Equal(JobState.Review, job.State);
        Assert.Null(job.AnalysisProblem);
        Assert.Equal(Kenny.Core.Ai.MetadataPrompt.Version, job.PromptVersion);
        Assert.Equal((1000, 500), (job.ChatPromptTokens, job.ChatCompletionTokens));
        Assert.Equal(4000 + 1750, job.CostMicroUsd);
        var reply = await File.ReadAllTextAsync(kenny.Folders.File(job.Id, JobFolders.AiReply), Ct);
        Assert.Contains("Rechnung Musterfirma", reply, StringComparison.Ordinal);
        // The AI read Mistral's text.
        var user = mistral.ChatRequests[0].RootElement.GetProperty("messages")[1].GetProperty("content").GetString() ?? "";
        Assert.Contains("# Synthetisches Testdokument", user, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Failing_analysis_still_reaches_the_review()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        using var mistral = new MistralMock().Ocr(200, MistralMock.Answer("Text")).Chat((401, "{}"));
        await using var kenny = await Compare(mistral).StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        Assert.Equal(JobState.Review, job.State);
        Assert.Equal(Kenny.Core.Ai.AnalysisProblem.Unauthorized, job.AnalysisProblem);
        Assert.False(kenny.Folders.Exists(job.Id, JobFolders.AiReply));
    }

    [Fact]
    public async Task Failing_mistral_falls_back_to_tesseract()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        using var mistral = new MistralMock().Ocr(500);
        await using var kenny = await Compare(mistral).StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        Assert.Equal(JobState.Review, job.State);
        Assert.Equal(OcrEngine.Tesseract, job.TextSource);
        Assert.Equal(MistralOcrProblem.ServerError, job.MistralProblem);
        Assert.Equal(0, job.CostMicroUsd);
    }

    [Fact]
    public async Task Daily_limit_skips_mistral_without_a_request()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        using var mistral = new MistralMock().Ocr(200, MistralMock.Answer("Text"));
        await using var kenny = await Compare(mistral, dailyLimit: 0.003m).StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        Assert.Equal(MistralOcrProblem.DailyLimit, job.MistralProblem);
        Assert.Equal(OcrEngine.Tesseract, job.TextSource);
        Assert.Equal(0, mistral.OcrRequests);
    }

    [Fact]
    public async Task Duplex_job_becomes_one_pdf_of_all_sides()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        await using var kenny = await new JobHarness(null, null, ("PagesInFeeder", "2")).StartAsync();

        var job = await kenny.ScanAndProcessAsync(JobHarness.Duplex);

        Assert.Equal(JobState.Review, job.State);
        var pages = await kenny.Processor.PagesAsync(job.Id, Ct);
        Assert.Equal(4, pages?.Count);
        Assert.Equal(0, job.BlankPages);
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
        await kenny.Folders.WritePageAsync(job.Id, 1, Kenny.FakeScanner.FakePages.Jpeg(1, 300, "RGB24"), "image/jpeg", Ct);
        await kenny.Store.AddAsync(job, Ct);

        await kenny.StartAsync();

        Assert.Equal(JobState.Review, (await kenny.WaitForProcessingAsync(job.Id)).State);
    }

    [Fact]
    public async Task Old_database_schema_is_recreated_with_its_job_folders_removed()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var orphan = JobFolders.NewId();
        kenny.Folders.Create(orphan);
        // The jobs folder and the database share the harness's data folder.
        var database = Path.Combine(Path.GetDirectoryName(kenny.Folders.Root) ?? "", "kenny.db");
        await using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={database}"))
        {
            await db.OpenAsync(Ct);
            await using var command = db.CreateCommand();
            command.CommandText = "PRAGMA user_version = 1";
            await command.ExecuteNonQueryAsync(Ct);
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        await kenny.StartAsync();

        Assert.False(Directory.Exists(Path.Combine(kenny.Folders.Root, orphan)));
        Assert.Empty(await kenny.Store.ListOpenAsync(Ct));
        Assert.Equal(0m, (await kenny.Spending.SummaryAsync(Ct)).TodayUsd);
    }
}
