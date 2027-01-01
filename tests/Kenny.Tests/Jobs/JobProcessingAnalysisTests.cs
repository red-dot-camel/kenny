using System.Text.Json;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Documents;
using Kenny.Core.Jobs;
using Kenny.Core.Ocr;
using Kenny.Tests.Ocr;

namespace Kenny.Tests.Jobs;

/// <summary>The AI and remote-OCR branches of job processing. <see cref="JobProcessingTests"/> keeps the Essential pipeline and privacy cases.</summary>
[Extended("real OCR per case to cover each Mistral and local-AI branch; JobProcessingTests covers the pipeline, the no-AI privacy path and the fallback")]
public sealed class JobProcessingAnalysisTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Compare_feeds_mistral_text_to_the_ai_and_records_the_cost()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        using var mistral = new MistralMock().Ocr(200, MistralMock.Answer("# Synthetisches Testdokument"));
        await using var kenny = await JobProcessingTests.Compare(mistral).StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        Assert.Equal(JobState.Review, job.State);
        Assert.Equal(PageTextEngine.Mistral, job.TextSource);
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
            .Chat(
                (200, MistralMock.ChatAnswer(MistralMock.ValidReply)),
                (200, MistralMock.ChatAnswer(TagReply())));
        await using var kenny = await JobProcessingTests.Compare(mistral).StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        Assert.True(job.State == JobState.Review, job.ProcessingProblem?.ToString() ?? job.State.ToString());
        Assert.Null(job.AnalysisProblem);
        Assert.Equal(Kenny.Core.Ai.MetadataPrompt.Version, job.PromptVersion);
        Assert.Equal((2000, 1000), (job.ChatPromptTokens, job.ChatCompletionTokens));
        Assert.Equal(4000 + 3500, job.CostMicroUsd);
        var reply = await File.ReadAllTextAsync(kenny.Folders.File(job.Id, JobFolders.AiReply), Ct);
        Assert.Contains("Rechnung Musterfirma", reply, StringComparison.Ordinal);
        Assert.True(kenny.Folders.Exists(job.Id, JobFolders.AiTagReply));
        // The AI read Mistral's text.
        var user = mistral.ChatRequests[0].RootElement.GetProperty("messages")[1].GetProperty("content").GetString() ?? "";
        Assert.Contains("# Synthetisches Testdokument", user, StringComparison.Ordinal);
    }

    static string TagReply(string evidence = "# Synthetisches Testdokument") => $$"""
        {"tags":[
          {"name":"Versicherung","tag":"Versicherung","urteil":"nein","grund":"Nicht belegt.","beleg":""},
          {"name":"Fahrzeug","tag":"Fahrzeug","urteil":"nein","grund":"Nicht belegt.","beleg":""},
          {"name":"Nachlass","tag":"Nachlass","urteil":"nein","grund":"Nicht belegt.","beleg":""},
          {"name":"Rechnung","tag":"Rechnung","urteil":"ja","grund":"Rechnung.","beleg":{{JsonSerializer.Serialize(evidence)}}},
          {"name":"Urkunde","tag":"Urkunde","urteil":"nein","grund":"Nicht belegt.","beleg":""},
          {"name":"Nebenkosten JJJJ","tag":"Nebenkosten 2024","urteil":"nein","grund":"Nicht belegt.","beleg":""}
        ]}
        """;

    [Fact]
    public async Task Failing_analysis_still_reaches_the_review()
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        using var mistral = new MistralMock().Ocr(200, MistralMock.Answer("Text")).Chat((401, "{}"));
        await using var kenny = await JobProcessingTests.Compare(mistral).StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        Assert.Equal(JobState.Review, job.State);
        Assert.Equal(Kenny.Core.Ai.AnalysisProblem.Unauthorized, job.AnalysisProblem);
        Assert.False(kenny.Folders.Exists(job.Id, JobFolders.AiReply));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Local_analysis_reaches_review_without_sending_the_document_to_the_cloud(bool succeeds)
    {
        Tools.SkipUnlessOcrToolsAreInstalled();
        using var local = new MistralMock();
        if (succeeds)
            local.Chat(
                (200, MistralMock.ChatAnswer(MistralMock.ValidReply)),
                (200, MistralMock.ChatAnswer(TagReply("Testdokument"))));
        else
            local.Chat((401, "{}"));
        using var cloud = new MistralMock();
        await using var kenny = await new JobHarness(null, options =>
        {
            JobProcessingTests.UseSmallerOcrPages(options);
            options.Context.File = JobHarness.ParityContext;
            options.Ai.Url = cloud.Url;
            options.Ai.Provider = AiProvider.Local;
            options.Ai.Local = new LocalAiOptions
            {
                Endpoint = new UriBuilder(local.Url) { Host = "127.0.0.1", Path = "/v1/" }.Uri.AbsoluteUri,
                Model = "synthetic-local-model",
            };
        }).StartAsync();

        var job = await kenny.ScanAndProcessAsync();

        Assert.Equal(JobState.Review, job.State);
        Assert.Equal(PageTextEngine.Tesseract, job.TextSource);
        Assert.Equal(succeeds ? null : AnalysisProblem.Unauthorized, job.AnalysisProblem);
        Assert.Null(job.TagProblem);
        Assert.Equal(succeeds, kenny.Folders.Exists(job.Id, JobFolders.AiReply));
        Assert.Equal(succeeds, kenny.Folders.Exists(job.Id, JobFolders.AiTagReply));
        Assert.Equal(succeeds ? 2 : 1, local.ChatRequests.Count);
        Assert.Empty(cloud.Server.LogEntries);
        Assert.Equal(0, job.CostMicroUsd);
    }
}
