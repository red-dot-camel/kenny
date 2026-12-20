using Kenny.Core.Escl;
using Kenny.Core.Jobs;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Tests.Jobs;

public sealed class JobRunnerTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Page_by_page_scans_one_page_per_command_and_rescan_replaces_the_last()
    {
        await using var kenny = await new JobHarness().StartAsync();

        var id = await kenny.StartJobAsync();
        var job = await kenny.WaitForScanAsync(id);
        Assert.Equal(1, job.Pages);
        Assert.Null(job.ScanProblem);

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.ScanAsync(id, ScanAction.Next, Ct));
        Assert.Equal(2, (await kenny.WaitForScanAsync(id)).Pages);
        var second = File.GetLastWriteTimeUtc(kenny.Folders.Page(id, 2)!); // Page 2 was just checked to exist.

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.ScanAsync(id, ScanAction.Rescan, Ct));
        job = await kenny.WaitForScanAsync(id);
        Assert.Equal(2, job.Pages);
        Assert.Equal(["page-001.jpg", "page-002.jpg"], kenny.Folders.Pages(id).Select(Path.GetFileName));
        Assert.True(File.GetLastWriteTimeUtc(kenny.Folders.Page(id, 2)!) >= second); // Rescan rewrote page 2.
    }

    [Fact]
    public async Task Duplex_job_stores_both_sides_of_every_sheet()
    {
        await using var kenny = await new JobHarness(null, null, ("PagesInFeeder", "2")).StartAsync();

        var job = await kenny.WaitForScanAsync(await kenny.StartJobAsync(JobHarness.Duplex));

        Assert.Equal(4, job.Pages);
        Assert.Null(job.ScanProblem);
    }

    [Fact]
    public async Task Rescan_is_refused_for_duplex_jobs()
    {
        await using var kenny = await new JobHarness().StartAsync();
        var id = await kenny.StartJobAsync(JobHarness.Duplex);
        await kenny.WaitForScanAsync(id);

        Assert.Equal(JobCommandResult.NothingToRescan, await kenny.Runner.ScanAsync(id, ScanAction.Rescan, Ct));
    }

    [Fact]
    public async Task Empty_feeder_leaves_the_job_open_without_pages()
    {
        await using var kenny = await new JobHarness(null, null, ("PagesInFeeder", "0")).StartAsync();

        var id = await kenny.StartJobAsync(JobHarness.Duplex);
        var job = await kenny.WaitForScanAsync(id);

        Assert.Equal(ScanProblem.FeederEmpty, job.ScanProblem);
        Assert.Equal(JobState.Scanning, job.State);
        Assert.Equal(JobCommandResult.NoPages, await kenny.Runner.FinishScanningAsync(id, Ct));
    }

    [Fact]
    public async Task Paper_jam_keeps_the_pages_received_so_far()
    {
        await using var kenny = await new JobHarness(null, null, ("JamAfterPage", "1")).StartAsync();

        var job = await kenny.WaitForScanAsync(await kenny.StartJobAsync(JobHarness.Duplex));

        Assert.Equal(ScanProblem.PaperJam, job.ScanProblem);
        Assert.Equal(1, job.Pages);
    }

    [Fact]
    public async Task Busy_scanner_is_reported_after_the_busy_wait()
    {
        await using var kenny = await new JobHarness(null, null, ("Busy", "true")).StartAsync();

        var job = await kenny.WaitForScanAsync(await kenny.StartJobAsync());

        Assert.Equal(ScanProblem.Busy, job.ScanProblem);
    }

    [Fact]
    public async Task Stopped_scanner_is_not_ready()
    {
        await using var kenny = await new JobHarness(null, null, ("State", "Stopped")).StartAsync();

        var job = await kenny.WaitForScanAsync(await kenny.StartJobAsync());

        Assert.Equal(ScanProblem.NotReady, job.ScanProblem);
    }

    [Fact]
    public async Task Stalled_page_cancels_the_scanner_job()
    {
        var timings = JobHarness.Fast with { StallTimeout = TimeSpan.FromMilliseconds(200) };
        await using var kenny = await new JobHarness(timings, null, ("PageDelayMs", "60000")).StartAsync();

        var job = await kenny.WaitForScanAsync(await kenny.StartJobAsync());

        Assert.Equal(ScanProblem.PageTimeout, job.ScanProblem);
        Assert.Equal(ScannerState.Idle, (await kenny.Client.GetStatusAsync(Ct)).State);
    }

    [Fact]
    public async Task Cancel_stops_a_running_scan_and_deletes_the_job_folder()
    {
        await using var kenny = await new JobHarness(null, null, ("PageDelayMs", "60000")).StartAsync();
        var id = await kenny.StartJobAsync();
        Assert.Equal(JobCommandResult.ScanRunning, await kenny.Runner.ScanAsync(id, ScanAction.Next, Ct));

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.CancelAsync(id, Ct));

        var job = await kenny.Store.GetAsync(id, Ct);
        Assert.Equal(JobState.Cancelled, job?.State);
        Assert.False(job?.Scanning);
        Assert.False(Directory.Exists(Path.Combine(kenny.Folders.Root, id)));
        Assert.Equal(ScannerState.Idle, (await kenny.Client.GetStatusAsync(Ct)).State);
    }

    [Fact]
    public async Task Finishing_ends_scanning_once()
    {
        await using var kenny = await new JobHarness().StartAsync();
        var id = await kenny.StartJobAsync();
        await kenny.WaitForScanAsync(id);

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.FinishScanningAsync(id, Ct));
        Assert.NotEqual(JobState.Scanning, (await kenny.Store.GetAsync(id, Ct))?.State);
        Assert.Equal(JobCommandResult.WrongState, await kenny.Runner.FinishScanningAsync(id, Ct));
        Assert.Equal(JobCommandResult.WrongState, await kenny.Runner.ScanAsync(id, ScanAction.Next, Ct));
    }

    [Theory]
    [InlineData("Other", JobHarness.PageByPage, JobCommandResult.UnknownScanner)]
    [InlineData(JobHarness.ScannerName, "other", JobCommandResult.UnknownPreset)]
    public async Task Unknown_scanner_or_preset_creates_no_job(string scanner, string preset, JobCommandResult expected)
    {
        await using var kenny = await new JobHarness().StartAsync();

        var start = await kenny.Runner.StartAsync("tester", scanner, preset, Ct);

        Assert.Equal(new JobStart(null, expected), start);
        Assert.Empty(await kenny.Store.ListOpenAsync(Ct));
    }

    [Fact]
    public async Task Scan_interrupted_by_a_restart_is_marked_and_keeps_its_pages()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var job = await Seed(kenny, scanning: true, updated: DateTimeOffset.UtcNow);
        await kenny.Folders.WritePageAsync(job.Id, 1, [1, 2, 3], "image/jpeg", Ct);
        await File.WriteAllBytesAsync(Path.Combine(kenny.Folders.Root, job.Id, ".tmp-leftover"), [0], Ct);

        await kenny.StartAsync();

        var recovered = await kenny.Store.GetAsync(job.Id, Ct);
        Assert.False(recovered?.Scanning);
        Assert.Equal(ScanProblem.Interrupted, recovered?.ScanProblem);
        Assert.Equal(1, recovered?.Pages);
        Assert.Equal(["page-001.jpg"], Directory.EnumerateFiles(Path.Combine(kenny.Folders.Root, job.Id)).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Open_job_untouched_for_the_retention_period_is_deleted_on_start()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var old = await Seed(kenny, scanning: false, updated: DateTimeOffset.UtcNow.AddDays(-15));
        var recent = await Seed(kenny, scanning: false, updated: DateTimeOffset.UtcNow.AddDays(-13));

        await kenny.StartAsync();

        Assert.Equal(JobState.Cancelled, (await kenny.Store.GetAsync(old.Id, Ct))?.State);
        Assert.False(Directory.Exists(Path.Combine(kenny.Folders.Root, old.Id)));
        Assert.Equal(JobState.Scanning, (await kenny.Store.GetAsync(recent.Id, Ct))?.State);
    }

    [Fact]
    public async Task Accept_ends_the_review_records_the_reviewer_and_keeps_the_folder()
    {
        await using var kenny = await new JobHarness().StartAsync();
        var id = await kenny.SeedReviewAsync(new ReviewDraft { Title = "Testrechnung" }, mistralText: "Synthetischer Text");

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.AcceptAsync(id, "erika", Ct));

        var job = await kenny.Store.GetAsync(id, Ct);
        Assert.Equal(JobState.Done, job?.State);
        Assert.Equal("erika", job?.ReviewedBy);
        Assert.NotNull(job?.Reviewed);
        Assert.True(kenny.Folders.Exists(id, JobFolders.DocumentPdf));
        Assert.True(kenny.Folders.Exists(id, JobFolders.MistralText));
        Assert.True(kenny.Folders.Exists(id, JobFolders.ReviewDraft));
    }

    [Fact]
    public async Task Accept_is_refused_for_a_job_that_is_not_in_review_or_has_no_draft()
    {
        await using var kenny = await new JobHarness().StartAsync();
        var done = await kenny.SeedReviewAsync(new ReviewDraft { Title = "Testrechnung" });
        await kenny.Runner.AcceptAsync(done, "erika", Ct);
        var withoutDraft = await kenny.SeedReviewAsync(new ReviewDraft { Title = "Testrechnung" });
        kenny.Folders.Remove(withoutDraft, JobFolders.ReviewDraft);
        var scanning = await Seed(kenny, scanning: false, updated: DateTimeOffset.UtcNow);

        Assert.Equal(JobCommandResult.WrongState, await kenny.Runner.AcceptAsync(done, "max", Ct));
        Assert.Equal(JobCommandResult.InvalidDraft, await kenny.Runner.AcceptAsync(withoutDraft, "erika", Ct));
        Assert.Equal(JobCommandResult.WrongState, await kenny.Runner.AcceptAsync(scanning.Id, "erika", Ct));
        Assert.Equal(JobCommandResult.NotFound, await kenny.Runner.AcceptAsync("missing", "erika", Ct));
        Assert.Equal("erika", (await kenny.Store.GetAsync(done, Ct))?.ReviewedBy);
    }

    [Fact]
    public async Task Accept_is_refused_when_the_browser_has_a_stale_draft_revision()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var id = await kenny.SeedReviewAsync(new ReviewDraft { Title = "Testrechnung" });
        var stale = await kenny.Drafts.GetAsync(id, Ct);
        var newer = await kenny.Drafts.GetAsync(id, Ct);
        Assert.NotNull(stale);
        Assert.NotNull(newer);
        newer.Title = "Aktualisierte Testrechnung";
        Assert.Equal(DraftSaveStatus.Saved, (await kenny.Drafts.SaveAsync(id, newer, Ct)).Status);

        Assert.Equal(
            JobCommandResult.StaleDraft,
            await kenny.Runner.AcceptAsync(id, "erika", stale.Revision, Ct));
        Assert.Equal(JobState.Review, (await kenny.Store.GetAsync(id, Ct))?.State);
        Assert.Null((await kenny.Store.GetAsync(id, Ct))?.Reviewed);
    }

    [Fact]
    public async Task Accept_rechecks_validation_on_the_server()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var id = await kenny.SeedReviewAsync(new ReviewDraft { Title = " " });
        var draft = await kenny.Drafts.GetAsync(id, Ct);
        Assert.NotNull(draft);

        Assert.Equal(
            JobCommandResult.InvalidDraft,
            await kenny.Runner.AcceptAsync(id, "erika", draft.Revision, Ct));
        Assert.Equal(JobState.Review, (await kenny.Store.GetAsync(id, Ct))?.State);
    }

    [Fact]
    public async Task Done_job_is_never_deleted_by_retention()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var job = await Seed(kenny, scanning: false, updated: DateTimeOffset.UtcNow.AddDays(-400));
        await kenny.Store.UpdateAsync(job.Id, j => j.State = JobState.Done, Ct);
        await kenny.Database().Jobs.Where(j => j.Id == job.Id)
            .ExecuteUpdateAsync(u => u.SetProperty(j => j.Updated, DateTimeOffset.UtcNow.AddDays(-400)), Ct);

        await kenny.StartAsync();

        Assert.Equal(JobState.Done, (await kenny.Store.GetAsync(job.Id, Ct))?.State);
        Assert.True(Directory.Exists(Path.Combine(kenny.Folders.Root, job.Id)));
    }

    static async Task<Job> Seed(JobHarness kenny, bool scanning, DateTimeOffset updated)
    {
        var job = new Job
        {
            Id = JobFolders.NewId(),
            User = "tester",
            Scanner = JobHarness.ScannerName,
            Preset = JobHarness.PageByPage,
            State = JobState.Scanning,
            Scanning = scanning,
            Created = updated,
            Updated = updated,
        };
        kenny.Folders.Create(job.Id);
        return await kenny.Store.AddAsync(job, Ct);
    }
}
