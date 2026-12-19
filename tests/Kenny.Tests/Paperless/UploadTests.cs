using Kenny.Core.Configuration;
using Kenny.Core.Jobs;
using Kenny.Core.Paperless;
using Kenny.Tests.Jobs;

namespace Kenny.Tests.Paperless;

public sealed class UploadTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static ReviewDraft Draft(OcrEngine fullText = OcrEngine.Tesseract) => new()
    {
        Title = "Rechnung Bürostuhl",
        Date = "2024-03-01",
        Correspondent = "Neue Möbel GmbH",
        DocumentType = "Rechnung",
        Tags = { "Versicherung", "Büro" },
        Fields =
        {
            new DraftField { Name = "Rechnungsbetrag", Value = "123,45 EUR" },
            new DraftField { Name = "Rechnungsnummer", Value = "2024-118" },
            new DraftField { Name = "Fälligkeit", Value = "" },
        },
        Summary = "Rechnung der Neue Möbel GmbH über einen Bürostuhl.",
        FullText = fullText,
    };

    static async Task<JobHarness> HarnessAsync(Action<FakePaperless>? setUp = null)
    {
        var harness = new JobHarness();
        harness.Paperless.WithUsualFields();
        harness.Paperless.AddLabel(harness.Paperless.DocumentTypes, "Rechnung");
        harness.Paperless.AddLabel(harness.Paperless.Tags, "Versicherung");
        setUp?.Invoke(harness.Paperless);
        await harness.PrepareAsync();
        await harness.StartAsync();
        return harness;
    }

    static int FieldId(FakePaperless paperless, string name) => paperless.CustomFields.Single(f => f.Name == name).Id;

    [Fact]
    public async Task Reviewed_job_is_uploaded_finished_and_its_scan_deleted()
    {
        await using var harness = await HarnessAsync(p => p.AutoTag = 999);
        var id = await harness.SeedReviewAsync(Draft());

        Assert.Equal(JobCommandResult.Accepted, await harness.Runner.UploadAsync(id, Ct));
        var job = await harness.WaitForUploadAsync(id);

        var paperless = harness.Paperless;
        Assert.Equal(JobState.Done, job.State);
        Assert.False(Directory.Exists(Path.GetDirectoryName(harness.Folders.File(id, JobFolders.DocumentPdf))));
        var document = Assert.Single(paperless.Documents);
        Assert.Equal(document.Id, job.PaperlessDocumentId);
        Assert.False(job.AlreadyInPaperless);
        Assert.Equal("Rechnung Bürostuhl", document.Title);
        Assert.Equal("2024-03-01", document.Created);
        Assert.Null(document.Owner);
        Assert.Equal(paperless.Correspondents.Single(c => c.Name == "Neue Möbel GmbH").Id, document.Correspondent);
        Assert.Equal(paperless.DocumentTypes.Single().Id, document.DocumentType);
        Assert.Contains(999, document.Tags);
        Assert.Contains(paperless.Tags.Single(t => t.Name == "Büro").Id, document.Tags);
        Assert.Equal("EUR123.45", document.Field(FieldId(paperless, "Rechnungsbetrag")));
        Assert.Equal("2024-118", document.Field(FieldId(paperless, "Rechnungsnummer")));
        Assert.Null(document.Field(FieldId(paperless, "Fälligkeit")));
        Assert.Equal("Scan-App", document.Field(FieldId(paperless, "Quelle")));
        Assert.Equal(["KI · Rechnung der Neue Möbel GmbH über einen Bürostuhl."], document.Notes);
        Assert.Equal("Tesseract-Text", document.Content);
        Assert.Equal(1, paperless.Count("POST api/documents/post_document"));
    }

    [Fact]
    public async Task New_labels_are_created_without_matching_and_without_owner()
    {
        await using var harness = await HarnessAsync();
        var id = await harness.SeedReviewAsync(Draft());

        await harness.Runner.UploadAsync(id, Ct);
        await harness.WaitForUploadAsync(id);

        var correspondent = harness.Paperless.Correspondents.Single(c => c.Name == "Neue Möbel GmbH");
        var tag = harness.Paperless.Tags.Single(t => t.Name == "Büro");
        Assert.Equal((0, (int?)null), (correspondent.MatchingAlgorithm ?? -1, correspondent.Owner));
        Assert.Equal((0, (int?)null), (tag.MatchingAlgorithm ?? -1, tag.Owner));
        Assert.Single(harness.Paperless.DocumentTypes);
    }

    [Fact]
    public async Task Existing_correspondent_is_found_despite_another_spelling()
    {
        await using var harness = await HarnessAsync(p => p.AddLabel(p.Correspondents, "Neue Möbel GmbH"));
        var draft = Draft();
        draft.Correspondent = "neue möbel gmbh";
        var id = await harness.SeedReviewAsync(draft);

        await harness.Runner.UploadAsync(id, Ct);
        var job = await harness.WaitForUploadAsync(id);

        Assert.Equal(JobState.Done, job.State);
        Assert.Single(harness.Paperless.Correspondents);
        Assert.Equal(harness.Paperless.Correspondents[0].Id, harness.Paperless.Documents[0].Correspondent);
    }

    [Fact]
    public async Task Mistral_full_text_becomes_the_document_content()
    {
        await using var harness = await HarnessAsync();
        var id = await harness.SeedReviewAsync(Draft(OcrEngine.Mistral), mistralText: "Rechnung über einen Bürostuhl mit Umlauten: äöüß\n");

        await harness.Runner.UploadAsync(id, Ct);
        var job = await harness.WaitForUploadAsync(id);

        Assert.Equal(JobState.Done, job.State);
        Assert.Equal(OcrEngine.Mistral, job.FullText);
        Assert.Equal("Rechnung über einen Bürostuhl mit Umlauten: äöüß", harness.Paperless.Documents[0].Content);
    }

    [Fact]
    public async Task Pdf_already_in_paperless_is_finished_and_not_uploaded_again()
    {
        var pdf = JobHarness.SyntheticPdf("already");
        await using var harness = await HarnessAsync(p => p.AddDocument(pdf));
        var id = await harness.SeedReviewAsync(Draft(), pdf: pdf);

        await harness.Runner.UploadAsync(id, Ct);
        var job = await harness.WaitForUploadAsync(id);

        Assert.Equal(JobState.Done, job.State);
        Assert.True(job.AlreadyInPaperless);
        Assert.Equal(0, harness.Paperless.Count("POST api/documents/post_document"));
        Assert.Equal("Rechnung Bürostuhl", Assert.Single(harness.Paperless.Documents).Title);
    }

    [Fact]
    public async Task Duplicate_refused_by_paperless_finishes_the_existing_document()
    {
        var pdf = JobHarness.SyntheticPdf("duplicate");
        await using var harness = await HarnessAsync(p =>
        {
            p.AddDocument(pdf);
            p.ChecksumLookupsToMiss = 1;
            p.Outcome = FakePaperless.TaskOutcome.FailureDuplicate;
        });
        var id = await harness.SeedReviewAsync(Draft(), pdf: pdf);

        await harness.Runner.UploadAsync(id, Ct);
        var job = await harness.WaitForUploadAsync(id);

        Assert.Equal(JobState.Done, job.State);
        Assert.True(job.AlreadyInPaperless);
        Assert.Equal(harness.Paperless.Documents[0].Id, job.PaperlessDocumentId);
        Assert.Single(harness.Paperless.Documents[0].Notes);
    }

    [Fact]
    public async Task Consumption_failure_keeps_the_scan_and_allows_a_new_review()
    {
        await using var harness = await HarnessAsync(p => p.Outcome = FakePaperless.TaskOutcome.Failure);
        var id = await harness.SeedReviewAsync(Draft());

        await harness.Runner.UploadAsync(id, Ct);
        var job = await harness.WaitForUploadAsync(id);

        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal(PaperlessProblem.ConsumptionFailed, job.UploadProblem);
        Assert.Null(job.PaperlessTaskId);
        Assert.True(harness.Folders.Exists(id, JobFolders.DocumentPdf));
        Assert.Equal(JobCommandResult.Accepted, await harness.Runner.BackToReviewAsync(id, Ct));
        Assert.Equal(JobState.Review, (await harness.Store.GetAsync(id, Ct))?.State);
    }

    [Fact]
    public async Task Wrong_token_fails_without_uploading()
    {
        await using var harness = await HarnessAsync(p => p.AcceptedToken = "another-token");
        var id = await harness.SeedReviewAsync(Draft());

        await harness.Runner.UploadAsync(id, Ct);
        var job = await harness.WaitForUploadAsync(id);

        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal(PaperlessProblem.Unauthorized, job.UploadProblem);
        Assert.Equal(0, harness.Paperless.Count("POST api/documents/post_document"));
    }

    [Fact]
    public async Task Missing_marker_field_fails_before_anything_is_created()
    {
        await using var harness = await HarnessAsync(p => p.CustomFields.RemoveAll(f => f.Name == "Quelle"));
        var id = await harness.SeedReviewAsync(Draft());

        await harness.Runner.UploadAsync(id, Ct);
        var job = await harness.WaitForUploadAsync(id);

        Assert.Equal(PaperlessProblem.MissingCustomField, job.UploadProblem);
        Assert.Equal("Quelle", job.UploadDetail);
        Assert.Empty(harness.Paperless.Correspondents);
        Assert.Equal(0, harness.Paperless.Count("POST api/documents/post_document"));
    }

    [Fact]
    public async Task Task_still_pending_fails_and_retry_asks_again_without_uploading_twice()
    {
        var harness = new JobHarness();
        await using var _ = harness;
        harness.Paperless.WithUsualFields();
        harness.Paperless.Outcome = FakePaperless.TaskOutcome.Pending;
        await harness.PrepareAsync();
        await harness.StartAsync();
        var id = await harness.SeedReviewAsync(Draft());
        // The task waits 10 s in the harness; moving its start back makes it overdue at once.
        await harness.Runner.UploadAsync(id, Ct);
        await WaitUntilAsync(() => harness.Paperless.Tasks.Count == 1);
        await harness.Store.UpdateAsync(id, j => j.PaperlessTaskSince = DateTimeOffset.UtcNow.AddHours(-1), Ct);
        var job = await harness.WaitForUploadAsync(id);
        Assert.Equal(PaperlessProblem.StillProcessing, job.UploadProblem);
        Assert.NotNull(job.PaperlessTaskId);

        harness.Paperless.Outcome = FakePaperless.TaskOutcome.Success;
        Assert.Equal(JobCommandResult.Accepted, await harness.Runner.RetryUploadAsync(id, Ct));
        job = await harness.WaitForUploadAsync(id);

        Assert.Equal(JobState.Done, job.State);
        Assert.Equal(1, harness.Paperless.Count("POST api/documents/post_document"));
    }

    [Fact]
    public async Task Retry_after_a_difference_writes_again_without_a_second_note()
    {
        await using var harness = await HarnessAsync(p => p.PatchesIgnoringFields = 1);
        var id = await harness.SeedReviewAsync(Draft());

        await harness.Runner.UploadAsync(id, Ct);
        var job = await harness.WaitForUploadAsync(id);
        Assert.Equal(PaperlessProblem.Mismatch, job.UploadProblem);
        Assert.Equal("Rechnungsbetrag, Rechnungsnummer, Quelle", job.UploadDetail);
        Assert.Equal(JobCommandResult.WrongState, await harness.Runner.BackToReviewAsync(id, Ct));

        await harness.Runner.RetryUploadAsync(id, Ct);
        job = await harness.WaitForUploadAsync(id);

        Assert.Equal(JobState.Done, job.State);
        Assert.Single(harness.Paperless.Documents[0].Notes);
        Assert.Equal(1, harness.Paperless.Count("POST api/documents/post_document"));
    }

    [Fact]
    public async Task Upload_in_progress_resumes_after_a_restart()
    {
        var pdf = JobHarness.SyntheticPdf("restart");
        var harness = new JobHarness();
        await using var _ = harness;
        harness.Paperless.WithUsualFields();
        var document = harness.Paperless.AddDocument(pdf);
        await harness.PrepareAsync();
        var id = await harness.SeedReviewAsync(Draft(), pdf: pdf);
        await harness.Store.UpdateAsync(id, j =>
        {
            j.State = JobState.Finishing;
            j.PaperlessDocumentId = document.Id;
        }, Ct);

        await harness.StartAsync();
        var job = await harness.WaitForUploadAsync(id);

        Assert.Equal(JobState.Done, job.State);
        Assert.Equal("Rechnung Bürostuhl", document.Title);
        Assert.Equal(0, harness.Paperless.Count("POST api/documents/post_document"));
    }

    static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The condition did not become true.");
            await Task.Delay(10, Ct);
        }
    }
}
