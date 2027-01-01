using System.Text.Json;
using Kenny.Core.Configuration;
using Kenny.Core.Documents;
using Kenny.Core.Imaging;
using Kenny.Core.Jobs;
using Kenny.Core.Ocr;
using Kenny.FakeScanner;
using Kenny.Tests.Ocr;
using WireMock;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Types;
using WireMock.Util;

namespace Kenny.Tests.Jobs;

/// <summary>Multi-sheet feeder jobs, overlapping documents and blank-page mapping through the full OCR pipeline.</summary>
[Extended("real OCR for several pages per case; JobProcessingTests and JobRunnerTests cover the single-page pipeline and capture")]
public sealed class JobProcessingFeederTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(JobHarness.Simplex, 2)]
    [InlineData(JobHarness.Duplex, 4)]
    public async Task Feeder_job_becomes_one_pdf_of_all_scanned_sides(string preset, int expectedPages)
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        await using var kenny = await new JobHarness(null, JobProcessingTests.UseSmallerOcrPages, ("PagesInFeeder", "2")).StartAsync();

        var job = await kenny.ScanAndProcessAsync(preset);

        Assert.Equal(JobState.Review, job.State);
        var pages = await kenny.Processor.PagesAsync(job.Id, Ct);
        Assert.Equal(expectedPages, pages?.Count);
        Assert.Equal(0, job.BlankPages);
    }

    [Fact]
    public async Task Another_duplex_document_is_saved_while_the_first_is_waiting_for_analysis()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        using var mistral = new MistralMock().Ocr(200, MistralMock.Answer("Synthetic OCR"));
        var analysing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseAnalysis = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = Ct;
        mistral.Server.Given(Request.Create().WithPath("/v1/chat/completions").UsingPost())
            .RespondWith(Response.Create().WithCallback(async _ =>
            {
                analysing.TrySetResult();
                await releaseAnalysis.Task.WaitAsync(cancellationToken);
                var response = new ResponseMessage
                {
                    StatusCode = 200,
                    BodyData = new BodyData
                    {
                        BodyAsString = MistralMock.ChatAnswer(MistralMock.ValidReply),
                        DetectedBodyType = BodyType.String,
                    },
                    BodyDestination = BodyDestinationFormat.String,
                };
                response.AddHeader("Content-Type", "application/json");
                return response;
            }));
        await using var kenny = await JobProcessingTests.Compare(mistral, scanner: [("PagesInFeeder", "1")]).StartAsync();
        var first = await kenny.StartJobAsync(JobHarness.Duplex);
        try
        {
            await analysing.Task.WaitAsync(TimeSpan.FromSeconds(90), Ct);
            Assert.Equal(ProcessingStep.Analysing, (await kenny.Store.GetAsync(first, Ct))?.Step);

            var next = await kenny.WaitForScanAsync(await kenny.StartJobAsync(JobHarness.Duplex));
            Assert.Equal(2, kenny.Folders.Pages(next.Id).Count);
            Assert.Equal(JobState.Processing, next.State);
            Assert.Equal(ProcessingStep.Waiting, next.Step);
            Assert.Equal(JobState.Processing, (await kenny.Store.GetAsync(first, Ct))?.State);
        }
        finally
        {
            releaseAnalysis.TrySetResult();
        }
    }

    [Fact]
    public async Task Omitted_blanks_keep_source_references_for_both_ocr_engines()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        using var mistral = new MistralMock().Ocr(200, MistralMock.Answer("First source", "Third source"));
        await using var kenny = new JobHarness(null, o =>
        {
            o.Ocr.Engine = OcrEngine.Compare;
            o.Ocr.TestDocumentsOnly = true;
            o.Mistral.Url = mistral.Url;
            o.Context.File = JobHarness.ParityContext;
        });
        await kenny.PrepareAsync();
        var id = JobFolders.NewId();
        kenny.Folders.Create(id);
        await kenny.Folders.WritePageAsync(id, 1, FakePages.Jpeg(1, 300, "RGB24"), "image/jpeg", Ct);
        await kenny.Folders.WritePageAsync(id, 2, FakePages.Jpeg(2, 300, "RGB24"), "image/jpeg", Ct);
        await kenny.Folders.WritePageAsync(id, 3, FakePages.Jpeg(3, 300, "RGB24"), "image/jpeg", Ct);
        var first = new EnhancedPage(1, 0, false, 0.02, false);
        var blank = new EnhancedPage(2, 0, false, 0.0001, true);
        var third = new EnhancedPage(3, 0, false, 0.02, false);
        var pages = PageMappings.Identify([first, blank, third], kenny.Folders.Pages(id));
        await kenny.Folders.WriteAsync(id, JobFolders.PagesJson, JsonSerializer.SerializeToUtf8Bytes(pages), Ct);
        await kenny.Folders.WriteAsync(id, JobFolders.EnhancedPage(1), FakePages.Jpeg(1, 300, "RGB24"), Ct);
        await kenny.Folders.WriteAsync(id, JobFolders.EnhancedPage(3), FakePages.Jpeg(3, 300, "RGB24"), Ct);
        await kenny.Store.AddAsync(new Job
        {
            Id = id,
            User = "tester",
            Scanner = JobHarness.ScannerName,
            Preset = JobHarness.PageByPage,
            State = JobState.Processing,
            Pages = 3,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        }, Ct);

        await kenny.StartAsync();
        var job = await kenny.WaitForProcessingAsync(id);

        Assert.Equal(JobState.Review, job.State);
        var manifest = await kenny.Processor.PagesAsync(id, Ct);
        Assert.Equal([1, null, 2], manifest?.Select(page => page.OcrPage));
        var tesseract = await kenny.Processor.OcrPagesAsync(id, OcrEngine.Tesseract, Ct);
        var mistralPages = await kenny.Processor.OcrPagesAsync(id, OcrEngine.Mistral, Ct);
        Assert.Equal([1, 3], tesseract?.Select(page => page.SourcePage));
        Assert.Equal([1, 3], mistralPages?.Select(page => page.SourcePage));
        Assert.Equal(["First source", "Third source"], mistralPages?.Select(page => page.Text));
        Assert.True(kenny.Folders.Exists(id, JobFolders.TesseractPagesJson));
        Assert.True(kenny.Folders.Exists(id, JobFolders.MistralPagesJson));
    }
}
