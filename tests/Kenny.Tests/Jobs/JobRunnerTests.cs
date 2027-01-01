using System.Data.Common;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Escl;
using Kenny.Core.Jobs;
using Kenny.Core.Maintenance;
using Kenny.Core.Transfer;
using Kenny.FakeScanner;
using Kenny.Tests.Ocr;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Hosting;

namespace Kenny.Tests.Jobs;

public sealed class JobRunnerTests
{
    const int CaptureTestResolution = 100;

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static void UseSmallCapturePages(KennyOptions options)
    {
        foreach (var preset in options.Presets)
            preset.Resolution = CaptureTestResolution;
    }

    [Fact]
    public async Task Stop_after_explicit_disposal_is_safe()
    {
        await using var kenny = await new JobHarness().StartAsync();

        kenny.Runner.Dispose();

        await ((IHostedService)kenny.Runner).StopAsync(CancellationToken.None);
    }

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
    public async Task Page_flush_failure_ends_the_scan_with_an_error_and_leaves_it_recoverable()
    {
        await using var kenny = await new JobHarness().StartAsync();
        kenny.Folders.FlushDirectory = _ => throw new IOException("Synthetic directory flush failure.");

        var id = await kenny.StartJobAsync();
        var job = await kenny.WaitForScanAsync(id);

        Assert.Equal(JobState.Scanning, job.State);
        Assert.Equal(ScanProblem.Error, job.ScanProblem);
        Assert.Equal(0, job.Pages);
        Assert.Throws<IOException>(() => kenny.Folders.Pages(id));
        kenny.Folders.FlushDirectory = DirectoryFlush.FlushDurably;
        Assert.Single(kenny.Folders.Pages(id));
    }

    [Fact]
    public async Task Disk_full_during_capture_reports_an_error_and_rescan_recovers_after_freeing_space()
    {
        await using var kenny = await new JobHarness().StartAsync();
        kenny.Folders.FlushDirectory = _ => throw new IOException("Synthetic disk full.", 28);

        var id = await kenny.StartJobAsync();
        var job = await kenny.WaitForScanAsync(id);

        Assert.Equal(JobState.Scanning, job.State);
        Assert.Equal(ScanProblem.Error, job.ScanProblem);
        Assert.Equal(0, job.Pages);

        // Recovery action: free disk space; the page that was written is found again and nothing is half-written.
        kenny.Folders.FlushDirectory = DirectoryFlush.FlushDurably;
        Assert.Single(kenny.Folders.Pages(id));
    }

    [Fact]
    public async Task Duplex_job_stores_both_sides_of_every_sheet()
    {
        await using var kenny = await new JobHarness(null, UseSmallCapturePages, ("PagesInFeeder", "2")).StartAsync();

        var job = await kenny.WaitForScanAsync(await kenny.StartJobAsync(JobHarness.Duplex));

        Assert.Equal(4, job.Pages);
        Assert.Null(job.ScanProblem);
        Assert.NotEqual(JobState.Scanning, job.State);
    }

    [Fact]
    public async Task Simplex_job_stores_one_page_per_sheet_and_moves_to_processing()
    {
        await using var kenny = await new JobHarness(null, UseSmallCapturePages, ("Duplex", "false"), ("PagesInFeeder", "2")).StartAsync();

        var job = await kenny.WaitForScanAsync(await kenny.StartJobAsync(JobHarness.Simplex));

        Assert.Equal(2, job.Pages);
        Assert.Null(job.ScanProblem);
        Assert.NotEqual(JobState.Scanning, job.State);
        Assert.Equal(["page-001.jpg", "page-002.jpg"], kenny.Folders.Pages(job.Id).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Sane_simplex_job_commits_the_batch_through_the_existing_job_flow()
    {
        if (!OperatingSystem.IsLinux())
            return;
        Assert.SkipUnless(Tools.Has("sh"), "Needs sh.");
        using var temp = new TempFolder();
        var command = Path.Combine(temp.Path, "scanimage");
        await File.WriteAllTextAsync(command, """
            #!/bin/sh
            if [ "$1" = "--list-devices" ]; then
                printf 'e123:kenny-scanner\n'
                exit 0
            fi
            printf first > page-001.png
            printf second > page-002.png
            """, Ct);
        File.SetUnixFileMode(command, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        await using var kenny = await new JobHarness(null, options =>
        {
            options.Sane.Command = command;
            if (options.Scanners.Count > 0)
                options.Scanners[0].Backend = ScannerBackend.Sane;
        }).StartAsync();

        var job = await kenny.WaitForScanAsync(await kenny.StartJobAsync(JobHarness.Simplex));

        Assert.Equal(2, job.Pages);
        Assert.Null(job.ScanProblem);
        Assert.Equal(["page-001.png", "page-002.png"], kenny.Folders.Pages(job.Id).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Simplex_job_detects_jpeg_pages_labelled_as_generic_binary_data()
    {
        await using var kenny = await new JobHarness(null, UseSmallCapturePages,
            ("Duplex", "false"),
            ("PagesInFeeder", "2"),
            ("PageContentType", "application/octet-stream")).StartAsync();

        var job = await kenny.WaitForScanAsync(await kenny.StartJobAsync(JobHarness.Simplex));

        Assert.Equal(2, job.Pages);
        Assert.Null(job.ScanProblem);
        Assert.Equal(["page-001.jpg", "page-002.jpg"], kenny.Folders.Pages(job.Id).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Simplex_jam_keeps_pages_and_refuses_rescan()
    {
        await using var kenny = await new JobHarness(null, null, ("Duplex", "false"), ("JamAfterPage", "1")).StartAsync();
        var job = await kenny.WaitForScanAsync(await kenny.StartJobAsync(JobHarness.Simplex));

        Assert.Equal(ScanProblem.PaperJam, job.ScanProblem);
        Assert.Equal(JobState.Scanning, job.State);
        Assert.Single(kenny.Folders.Pages(job.Id));
        Assert.Equal(JobCommandResult.NothingToRescan, await kenny.Runner.ScanAsync(job.Id, ScanAction.Rescan, Ct));
    }

    [Fact]
    public async Task Simplex_retry_appends_remaining_sheets_to_a_partial_capture()
    {
        await using var kenny = await new JobHarness(null, UseSmallCapturePages, ("Duplex", "false"), ("PagesInFeeder", "2")).StartAsync();
        var job = await Seed(kenny, scanning: false, updated: DateTimeOffset.UtcNow, pages: 1,
            preset: JobHarness.Simplex, mode: ScanMode.Simplex);
        var firstPage = FakePages.Jpeg(1, CaptureTestResolution, "RGB24");
        await kenny.Folders.WritePageAsync(job.Id, 1, firstPage, "image/jpeg", Ct);

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.ScanAsync(job.Id, ScanAction.Next, Ct));
        var resumed = await kenny.WaitForScanAsync(job.Id);

        Assert.Equal(3, resumed.Pages);
        Assert.Null(resumed.ScanProblem);
        Assert.NotEqual(JobState.Scanning, resumed.State);
        Assert.Equal(firstPage, await File.ReadAllBytesAsync(kenny.Folders.Pages(job.Id)[0], Ct));
        Assert.Equal(["page-001.jpg", "page-002.jpg", "page-003.jpg"], kenny.Folders.Pages(job.Id).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Rescan_is_refused_for_duplex_jobs()
    {
        await using var kenny = await new JobHarness(null, null, ("JamAfterPage", "1")).StartAsync();
        var id = await kenny.StartJobAsync(JobHarness.Duplex);
        await kenny.WaitForScanAsync(id);

        Assert.Equal(JobCommandResult.NothingToRescan, await kenny.Runner.ScanAsync(id, ScanAction.Rescan, Ct));
    }

    [Theory]
    [InlineData(JobHarness.Simplex)]
    [InlineData(JobHarness.Duplex)]
    public async Task Empty_feeder_leaves_the_job_open_without_pages(string preset)
    {
        await using var kenny = await new JobHarness(null, null, ("PagesInFeeder", "0")).StartAsync();

        var id = await kenny.StartJobAsync(preset);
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
        Assert.Equal(JobState.Scanning, job.State);
        Assert.Single(kenny.Folders.Pages(job.Id));
    }

    [Fact]
    public async Task Busy_scanner_is_reported_after_the_busy_wait()
    {
        await using var kenny = await new JobHarness(null, null, ("Busy", "true")).StartAsync();

        var job = await kenny.WaitForScanAsync(await kenny.StartJobAsync());

        Assert.Equal(ScanProblem.Busy, job.ScanProblem);
    }

    [Fact]
    public async Task Delayed_duplex_publishes_its_first_page_and_keeps_it_when_capture_is_interrupted()
    {
        await using var kenny = await new JobHarness(null, UseSmallCapturePages, ("PageDelayMs", "60000")).StartAsync();
        Assert.Equal(ScannerState.Idle, (await kenny.Client.GetStatusAsync(Ct)).State);
        var id = await kenny.StartJobAsync(JobHarness.Duplex);
        await kenny.Scanner.ReleasePageAsync(Ct);
        var live = await kenny.WaitForJobAsync(id, job => job.Pages == 1, TimeSpan.FromSeconds(10));

        Assert.True(live.Scanning);
        Assert.Equal(1, live.Pages);
        Assert.Single(kenny.Folders.CapturedPages(id));

        var other = await kenny.WaitForScanAsync(await kenny.StartJobAsync());
        Assert.Equal(ScanProblem.Busy, other.ScanProblem);
        Assert.Equal(0, other.Pages);

        await kenny.StopAsync();
        var interrupted = await kenny.WaitForScanAsync(id);
        Assert.Equal(JobState.Scanning, interrupted.State);
        Assert.Equal(ScanProblem.Interrupted, interrupted.ScanProblem);
        Assert.Equal(1, interrupted.Pages);
        Assert.Single(kenny.Folders.Pages(id));
        Assert.Equal(ScannerState.Idle, (await kenny.Client.GetStatusAsync(Ct)).State);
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
    public async Task Authorized_cancel_stops_a_running_scan_and_deletes_the_job_folder()
    {
        await using var kenny = await new JobHarness(null, null, ("PageDelayMs", "60000")).StartAsync();
        var id = await kenny.StartJobAsync();

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.CancelForAsync(
            id, await kenny.TestUserAsync(), kenny.GetRequired<JobAccess>(), Ct).WaitAsync(TimeSpan.FromSeconds(15), Ct));

        Assert.Equal(JobState.Cancelled, (await kenny.Store.GetAsync(id, Ct))?.State);
        Assert.False(Directory.Exists(Path.Combine(kenny.Folders.Root, id)));
        Assert.Equal(ScannerState.Idle, (await kenny.Client.GetStatusAsync(Ct)).State);
    }

    [Fact]
    public async Task Cancel_rechecks_access_after_stopping_a_running_scan()
    {
        await using var kenny = await new JobHarness(null, null, ("PageDelayMs", "60000")).StartAsync();
        var id = await kenny.StartJobAsync();
        var caller = await kenny.TestUserAsync();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = kenny.Drafts.WithDraftGateAsync(id, async () =>
        {
            held.TrySetResult();
            await release.Task.WaitAsync(Ct);
            return true;
        }, Ct);
        await held.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        var cancel = kenny.Runner.CancelForAsync(id, caller, kenny.GetRequired<JobAccess>(), Ct);
        try
        {
            await kenny.WaitForScanAsync(id);
            await using var db = kenny.Database();
            await db.Accounts.Where(account => account.Id == caller.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(account => account.SecurityStamp, "revoked"), Ct);
        }
        finally
        {
            release.TrySetResult();
        }
        await gate;
        Assert.Equal(JobCommandResult.NotFound, await cancel.WaitAsync(TimeSpan.FromSeconds(15), Ct));
        Assert.Equal(JobState.Scanning, (await kenny.Store.GetAsync(id, Ct))?.State);
        Assert.True(Directory.Exists(Path.Combine(kenny.Folders.Root, id)));
    }

    [Fact]
    public async Task Cancel_waits_for_a_scan_that_is_still_being_started()
    {
        await using var kenny = await new JobHarness().StartAsync();
        var id = JobFolders.NewId();
        kenny.Folders.Create(id);
        await kenny.Store.AddAsync(new Job
        {
            Id = id,
            User = "tester",
            Scanner = JobHarness.ScannerName,
            Preset = JobHarness.PageByPage,
            State = JobState.Scanning,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        }, Ct);
        var caller = await kenny.TestUserAsync();
        var connection = kenny.GetRequired<DatabaseConnection>();
        var pause = new PauseJobLock();
        var scanAccess = new JobAccess(new InterceptedFactory(connection, pause));
        var committed = new SignalCommit();
        var cancelAccess = new JobAccess(new InterceptedFactory(connection, committed));
        var scan = kenny.Runner.ScanForAsync(id, ScanAction.Next, caller, scanAccess, Ct);
        try
        {
            await pause.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            var cancel = kenny.Runner.CancelForAsync(id, caller, cancelAccess, Ct);
            await committed.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            Assert.False(cancel.IsCompleted);
            pause.Resume.TrySetResult();
            Assert.Equal(JobCommandResult.WrongState, await scan.WaitAsync(TimeSpan.FromSeconds(15), Ct));
            Assert.Equal(JobCommandResult.Accepted, await cancel.WaitAsync(TimeSpan.FromSeconds(15), Ct));
            Assert.Equal(JobState.Cancelled, (await kenny.Store.GetAsync(id, Ct))?.State);
            Assert.False(Directory.Exists(Path.Combine(kenny.Folders.Root, id)));
        }
        finally
        {
            pause.Resume.TrySetResult();
        }
    }

    [Fact]
    public async Task Cancel_stops_a_scan_started_after_its_initial_access_check()
    {
        await using var kenny = await new JobHarness(
            JobHarness.Fast with { StallTimeout = TimeSpan.FromSeconds(60) }, null, ("PageDelayMs", "60000")).StartAsync();
        var id = JobFolders.NewId();
        kenny.Folders.Create(id);
        await kenny.Store.AddAsync(new Job
        {
            Id = id,
            User = "tester",
            Scanner = JobHarness.ScannerName,
            Preset = JobHarness.Duplex,
            Mode = ScanMode.Duplex,
            State = JobState.Scanning,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        }, Ct);
        var caller = await kenny.TestUserAsync();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = kenny.Drafts.WithDraftGateAsync(id, async () =>
        {
            held.TrySetResult();
            await release.Task.WaitAsync(Ct);
            return true;
        }, Ct);
        await held.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        var committed = new SignalCommit();
        var access = new JobAccess(new InterceptedFactory(kenny.GetRequired<DatabaseConnection>(), committed));
        var cancel = kenny.Runner.CancelForAsync(id, caller, access, Ct);
        try
        {
            await committed.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.ScanForAsync(
                id, ScanAction.Next, caller, kenny.GetRequired<JobAccess>(), Ct));
            await kenny.Scanner.WaitForFirstPageRequestAsync(TimeSpan.FromSeconds(30), Ct);
            Assert.Equal(ScannerState.Processing, (await kenny.Client.GetStatusAsync(Ct)).State);
        }
        finally
        {
            release.TrySetResult();
        }
        await gate;
        Assert.Equal(JobCommandResult.Accepted, await cancel.WaitAsync(TimeSpan.FromSeconds(15), Ct));
        Assert.Equal(JobState.Cancelled, (await kenny.Store.GetAsync(id, Ct))?.State);
        Assert.False(Directory.Exists(Path.Combine(kenny.Folders.Root, id)));
        Assert.Equal(ScannerState.Idle, (await kenny.Client.GetStatusAsync(Ct)).State);
    }

    [Fact]
    public async Task Starting_processing_waits_for_a_concurrent_discard_to_commit()
    {
        await using var kenny = await new JobHarness().StartAsync();
        var id = JobFolders.NewId();
        await kenny.Store.AddAsync(new Job
        {
            Id = id,
            User = "tester",
            Scanner = JobHarness.ScannerName,
            Preset = JobHarness.PageByPage,
            State = JobState.Processing,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        }, Ct);
        await using var db = kenny.Database();
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        var job = await db.Jobs.FromSql($"SELECT * FROM jobs WHERE id = {id} FOR UPDATE").SingleAsync(Ct);
        job.State = JobState.Cancelled;
        await db.SaveChangesAsync(Ct);
        var pending = kenny.Store.IsProcessingUnderLockAsync(id, Ct);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        await using var observer = kenny.Database();
        while (!await observer.Database.SqlQueryRaw<bool>("""
            SELECT EXISTS (
                SELECT 1 FROM pg_stat_activity
                WHERE datname = current_database() AND wait_event_type = 'Lock'
                    AND query LIKE '%FROM jobs%' AND query LIKE '%FOR UPDATE%'
            ) AS "Value"
            """).SingleAsync(Ct))
        {
            Assert.False(pending.IsCompleted);
            Assert.True(DateTime.UtcNow < deadline);
            await Task.Delay(20, Ct);
        }
        await transaction.CommitAsync(Ct);
        Assert.False(await pending.WaitAsync(TimeSpan.FromSeconds(10), Ct));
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

    [Fact]
    public async Task Authorized_scan_and_finish_use_the_guarded_job_update()
    {
        await using var kenny = await new JobHarness(null, options => options.Ai.Provider = AiProvider.None).StartAsync();
        var id = await kenny.StartJobAsync();
        await kenny.WaitForScanAsync(id);
        var caller = await kenny.TestUserAsync();
        var access = kenny.GetRequired<JobAccess>();

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.ScanForAsync(id, ScanAction.Next, caller, access, Ct));
        Assert.Equal(2, (await kenny.WaitForScanAsync(id)).Pages);
        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.FinishScanningForAsync(id, caller, access, Ct));
        Assert.NotEqual(JobState.Scanning, (await kenny.Store.GetAsync(id, Ct))?.State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Authorized_restart_changes_the_job_and_can_be_cancelled(bool analysis)
    {
        using var mistral = new MistralMock();
        await using var kenny = await new JobHarness(null, options =>
        {
            options.Ai.Url = mistral.Url;
            options.Ocr.Url = mistral.Url;
        }).StartAsync();
        var id = await kenny.SeedReviewAsync(new ReviewDraft { Title = "Synthetic title" });
        if (!analysis)
            await kenny.Store.UpdateAsync(id, job => job.State = JobState.Failed, Ct);
        using var maintenance = kenny.GetRequired<OperationGate>().TryBeginMaintenance();
        Assert.NotNull(maintenance);
        var caller = await kenny.TestUserAsync();
        var access = kenny.GetRequired<JobAccess>();

        var result = analysis
            ? await kenny.Runner.AnalyseAgainForAsync(id, caller, access, Ct)
            : await kenny.Runner.ProcessAgainForAsync(id, caller, access, Ct);

        Assert.Equal(JobCommandResult.Accepted, result);
        Assert.Equal(JobState.Processing, (await kenny.Store.GetAsync(id, Ct))?.State);
        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.CancelForAsync(id, caller, access, Ct)
            .WaitAsync(TimeSpan.FromSeconds(15), Ct));
        Assert.Equal(JobState.Cancelled, (await kenny.Store.GetAsync(id, Ct))?.State);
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
        var job = await Seed(kenny, scanning: true, updated: DateTimeOffset.UtcNow.AddDays(-15));
        await kenny.Folders.WritePageAsync(job.Id, 1, [1, 2, 3], "image/jpeg", Ct);
        await File.WriteAllBytesAsync(Path.Combine(kenny.Folders.Root, job.Id, ".tmp-leftover"), [0], Ct);

        await kenny.StartAsync();

        var recovered = await kenny.Store.GetAsync(job.Id, Ct);
        Assert.False(recovered?.Scanning);
        Assert.Equal(ScanProblem.Interrupted, recovered?.ScanProblem);
        Assert.Equal(1, recovered?.Pages);
        Assert.Equal(["page-001.jpg"], Directory.EnumerateFiles(Path.Combine(kenny.Folders.Root, job.Id)).Select(Path.GetFileName));
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(kenny.Folders.Pages(job.Id)[0], Ct));
    }

    [Fact]
    public async Task Startup_expires_only_old_empty_jobs_and_cleans_temporary_output()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var cutoff = DateTimeOffset.UtcNow.AddDays(-15);
        cutoff = cutoff.AddTicks(-(cutoff.Ticks % TimeSpan.TicksPerSecond));
        var old = await Seed(kenny, scanning: true, updated: cutoff, pages: 2);
        var recent = await Seed(kenny, scanning: false, updated: DateTimeOffset.UtcNow.AddDays(-13));
        var captured = await Seed(kenny, scanning: false, updated: cutoff);
        await kenny.Folders.WritePageAsync(captured.Id, 1, [1, 2, 3], "application/pdf", Ct);
        var captureTemp = kenny.Folders.TemporaryFile(captured.Id, ".pdf");
        await File.WriteAllBytesAsync(captureTemp, [0], Ct);
        await kenny.Folders.WriteAsync(old.Id, JobFolders.EnhancedPage(1), [0], Ct);
        var draft = await Seed(kenny, scanning: false, updated: cutoff, state: JobState.Review);
        Assert.Equal(DraftSaveStatus.Saved,
            (await kenny.Drafts.SaveAsync(draft.Id, new ReviewDraft { Title = "Synthetic draft" }, Ct)).Status);

        await kenny.StartAsync();

        Assert.Equal(JobState.Cancelled, (await kenny.Store.GetAsync(old.Id, Ct))?.State);
        Assert.False(Directory.Exists(Path.Combine(kenny.Folders.Root, old.Id)));
        Assert.Equal(JobState.Scanning, (await kenny.Store.GetAsync(recent.Id, Ct))?.State);
        var retained = await kenny.Store.GetAsync(captured.Id, Ct);
        Assert.Equal(JobState.Scanning, retained?.State);
        Assert.Equal(captured.Updated, retained?.Updated);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(kenny.Folders.Pages(captured.Id)[0], Ct));
        Assert.False(File.Exists(captureTemp));
        Assert.Equal(JobState.Review, (await kenny.Store.GetAsync(draft.Id, Ct))?.State);
        Assert.Equal("Synthetic draft", (await kenny.Drafts.GetAsync(draft.Id, Ct))?.Title);

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.ScanAsync(captured.Id, ScanAction.Next, Ct));
        Assert.Equal(2, (await kenny.WaitForScanAsync(captured.Id)).Pages);
        Assert.Equal(["page-001.pdf", "page-002.jpg"], kenny.Folders.Pages(captured.Id).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Periodic_cleanup_keeps_jammed_and_failed_captures_until_discarded()
    {
        var time = new RetentionTime();
        await using var kenny = await new JobHarness(time, null, o => o.Jobs.RetentionDays = 1, ("JamAfterPage", "1")).StartAsync();
        var jammed = await kenny.WaitForScanAsync(await kenny.StartJobAsync(JobHarness.Duplex));
        Assert.Equal(ScanProblem.PaperJam, jammed.ScanProblem);
        var jammedPage = Assert.Single(kenny.Folders.Pages(jammed.Id));
        var jammedBytes = await File.ReadAllBytesAsync(jammedPage, Ct);

        var failed = await Seed(kenny, scanning: false, updated: time.GetUtcNow());
        await kenny.Folders.WritePageAsync(failed.Id, 1, [1, 2, 3], "application/pdf", Ct);
        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.FinishScanningAsync(failed.Id, Ct));
        Assert.Equal(ProcessingProblem.UnsupportedPageFormat, (await kenny.WaitForProcessingAsync(failed.Id)).ProcessingProblem);
        var empty = await Seed(kenny, scanning: false, updated: time.GetUtcNow());
        var temps = new[] { jammed.Id, failed.Id }.Select(id => kenny.Folders.TemporaryFile(id, ".jpg")).ToArray();
        foreach (var temp in temps)
            await File.WriteAllBytesAsync(temp, [0], Ct);

        time.TickAfter(TimeSpan.FromHours(30));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (temps.Any(File.Exists) || (await kenny.Store.GetAsync(empty.Id, timeout.Token))?.State != JobState.Cancelled)
        {
            await Task.Delay(20, timeout.Token);
            time.TickAfter(TimeSpan.Zero);
        }

        var recovered = await kenny.Store.GetAsync(jammed.Id, Ct);
        Assert.Equal(JobState.Scanning, recovered?.State);
        Assert.Equal(ScanProblem.PaperJam, recovered?.ScanProblem);
        Assert.Equal(jammedBytes, await File.ReadAllBytesAsync(jammedPage, Ct));
        Assert.Equal(JobState.Failed, (await kenny.Store.GetAsync(failed.Id, Ct))?.State);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(kenny.Folders.Pages(failed.Id)[0], Ct));
        Assert.False(Directory.Exists(Path.Combine(kenny.Folders.Root, empty.Id)));

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.CancelAsync(failed.Id, Ct));
        Assert.Equal(JobState.Cancelled, (await kenny.Store.GetAsync(failed.Id, Ct))?.State);
        Assert.False(Directory.Exists(Path.Combine(kenny.Folders.Root, failed.Id)));
    }

    [Fact]
    public async Task Accept_files_one_document_with_pages_assets_values_reviewer_and_evidence()
    {
        await using var kenny = await new JobHarness(
            configure: options => options.Context.File = JobHarness.ParityContext).StartAsync();
        var id = await kenny.SeedReviewAsync(new ReviewDraft
        {
            Title = "Rechnung Versicherung",
            Date = "2024-03-01",
            Correspondent = "Musterfirma GmbH",
            DocumentType = "Rechnung",
            Tags = { "Versicherung" },
            Fields = { new DraftField { Name = "Rechnungsbetrag", Value = "EUR123.45" } },
            Summary = "Synthetische Rechnung.",
        });
        await kenny.Folders.WriteTextAsync(id, JobFolders.TesseractText,
            "Musterfirma GmbH, Rechnung vom 01.03.2024, Versicherung, 123,45 EUR.", Ct);
        await kenny.Folders.WriteTextAsync(id, JobFolders.TesseractPagesJson,
            """[{"Number":1,"SourcePage":1,"Text":"Musterfirma GmbH, Rechnung vom 01.03.2024, Versicherung, 123,45 EUR."}]""", Ct);
        await kenny.Folders.WriteTextAsync(id, JobFolders.AiReply,
            """{"titel":"Rechnung Musterfirma","datum":"2024-03-01","datumsbeleg":"vom 01.03.2024","korrespondent":"Musterfirma GmbH","partnerbeleg":"Musterfirma GmbH","typ":"Rechnung","typbeleg":"Rechnung","tags":[{"name":"Versicherung","beleg":"Versicherung"}],"felder":[{"name":"Rechnungsbetrag","wert":"EUR123.45","beleg":"123,45 EUR"}],"kurz":"Synthetische Rechnung.","unsicher":"","nicht_vorhanden":[],"entscheidung":""}""", Ct);

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.AcceptAsync(id, "erika", Ct));

        var job = await kenny.Store.GetAsync(id, Ct);
        Assert.Equal(JobState.Done, job?.State);
        Assert.Equal("erika", job?.ReviewedBy);
        Assert.NotNull(job?.Reviewed);
        Assert.NotNull(job?.DocumentId);
        var read = Assert.IsType<DocumentDetails>(
            await kenny.Documents.GetAsync(job!.DocumentId!.Value, await kenny.TestUserAsync(), Ct));
        Assert.Equal(job.DocumentId, read.Id);
        Assert.Equal("erika", read.ReviewedBy);
        Assert.True(read.HouseholdVisible);
        Assert.Equal(job.Reviewed, read.ReviewedAt);
        Assert.NotNull(read.FiledAt);
        Assert.Equal("Rechnung Versicherung", read.Title);
        Assert.Equal(new DateOnly(2024, 3, 1), read.DocumentDate);
        Assert.Equal("Musterfirma GmbH", read.Correspondent?.Name);
        Assert.Equal("Rechnung", read.Type?.Name);
        Assert.Equal("Versicherung", Assert.Single(read.Tags).Name);
        Assert.Equal(123.45m, Assert.Single(read.Fields).Number);
        Assert.NotEmpty(read.ReviewChecks);
        Assert.Equal([PageTextEngine.Tesseract], Assert.Single(read.Pages).Texts.Select(t => t.Engine).ToArray());
        Assert.Equal(
            [DocumentAssetKind.Original, DocumentAssetKind.ArchivePdf, DocumentAssetKind.Preview],
            read.Assets.Select(a => a.Kind).Order().ToArray());
        Assert.Equal([id], read.JobIds);
        Assert.All(read.Assets, asset => Assert.All(asset.Pages, page => Assert.Equal(Assert.Single(read.Pages).Id, page.PageId)));
        Assert.True(kenny.Folders.Exists(id, JobFolders.DocumentPdf));
        Assert.True(kenny.Folders.Exists(id, JobFolders.TesseractText));
        Assert.True(kenny.Folders.Exists(id, JobFolders.ReviewDraft));
        await using var verify = kenny.Database();
        Assert.Equal(1, await verify.Documents.CountAsync(Ct));
    }

    [Fact]
    public async Task Accept_can_explicitly_file_a_new_document_as_private()
    {
        await using var kenny = await new JobHarness().StartAsync();
        var id = await kenny.SeedReviewAsync(new ReviewDraft
        {
            Title = "Synthetic private document",
            HouseholdVisible = false,
        });

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.AcceptAsync(id, "erika", Ct));

        var job = await kenny.Store.GetAsync(id, Ct);
        var read = Assert.IsType<DocumentDetails>(
            await kenny.Documents.GetAsync(job!.DocumentId!.Value, await kenny.TestUserAsync(), Ct));
        Assert.False(read.HouseholdVisible);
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
        await using var db = kenny.Database();
        Assert.Equal(1, await db.Documents.CountAsync(Ct));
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
    public async Task Failed_filing_leaves_the_review_recoverable_and_retry_creates_one_document()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var id = await kenny.SeedReviewAsync(new ReviewDraft { Title = "Testrechnung" });
        var draft = await kenny.Drafts.GetAsync(id, Ct);
        Assert.NotNull(draft);
        await File.WriteAllTextAsync(kenny.ArchiveFolder, "not a directory", Ct);

        Assert.Equal(
            JobCommandResult.FilingFailed,
            await kenny.Runner.AcceptAsync(id, "erika", draft.Revision, Ct));
        var failed = await kenny.Store.GetAsync(id, Ct);
        Assert.Equal(JobState.Review, failed?.State);
        Assert.Null(failed?.Reviewed);
        Assert.Null(failed?.DocumentId);
        Assert.NotNull(await kenny.Drafts.GetAsync(id, Ct));
        await using (var verify = kenny.Database())
            Assert.Equal(0, await verify.Documents.CountAsync(Ct));

        File.Delete(kenny.ArchiveFolder);
        Assert.Equal(
            JobCommandResult.Accepted,
            await kenny.Runner.AcceptAsync(id, "erika", draft.Revision, Ct));
        Assert.Equal(JobState.Done, (await kenny.Store.GetAsync(id, Ct))?.State);
        await using var documents = kenny.Database();
        Assert.Equal(1, await documents.Documents.CountAsync(Ct));
    }

    [Fact]
    public async Task Lost_job_update_recovers_committed_document_without_reopening_source_files()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var id = await kenny.SeedReviewAsync(new ReviewDraft { Title = "Testrechnung" });
        var draft = await kenny.Drafts.GetAsync(id, Ct);
        Assert.NotNull(draft);
        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.AcceptAsync(id, "erika", Ct));
        var committed = (await kenny.Store.GetAsync(id, Ct))?.DocumentId;
        Assert.NotNull(committed);
        foreach (var file in new[]
        {
            kenny.Folders.Page(id, 1),
            kenny.Folders.File(id, JobFolders.EnhancedPage(1)),
            kenny.Folders.File(id, JobFolders.DocumentPdf),
            kenny.Folders.File(id, JobFolders.PagesJson),
        }.OfType<string>())
            File.Delete(file);
        await kenny.Store.UpdateAsync(id, job =>
        {
            job.State = JobState.Review;
            job.ReviewedBy = null;
            job.Reviewed = null;
            job.DocumentId = null;
        }, Ct);

        Assert.Equal(
            JobCommandResult.Accepted,
            await kenny.Runner.AcceptAsync(id, "max", draft.Revision, Ct));
        var recovered = await kenny.Store.GetAsync(id, Ct);
        Assert.Equal(committed, recovered?.DocumentId);
        Assert.Equal("erika", recovered?.ReviewedBy);
        await using var db = kenny.Database();
        Assert.Equal(1, await db.Documents.CountAsync(Ct));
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
        Assert.Equal(JobCommandResult.WrongState, await kenny.Runner.CancelAsync(job.Id, Ct));
    }

    sealed class PauseJobLock : DbCommandInterceptor
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FOR NO KEY UPDATE", StringComparison.Ordinal))
            {
                Entered.TrySetResult();
                await Resume.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    sealed class SignalCommit : DbTransactionInterceptor
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult();
            return Task.CompletedTask;
        }
    }

    sealed class InterceptedFactory(DatabaseConnection connection, IInterceptor interceptor) : IDbContextFactory<KennyDb>
    {
        public KennyDb CreateDbContext()
        {
            var builder = new DbContextOptionsBuilder<KennyDb>();
            KennyDb.Configure(builder, connection.ConnectionString);
            builder.AddInterceptors(interceptor);
            return new KennyDb(builder.Options);
        }
    }

    static async Task<Job> Seed(JobHarness kenny, bool scanning, DateTimeOffset updated, int pages = 0, JobState state = JobState.Scanning,
        string preset = JobHarness.PageByPage, ScanMode mode = ScanMode.PageByPage)
    {
        var job = new Job
        {
            Id = JobFolders.NewId(),
            User = "tester",
            Scanner = JobHarness.ScannerName,
            Preset = preset,
            Mode = mode,
            State = state,
            Scanning = scanning,
            Pages = pages,
            Created = updated,
            Updated = updated,
        };
        kenny.Folders.Create(job.Id);
        return await kenny.Store.AddAsync(job, Ct);
    }

    sealed class RetentionTime : TimeProvider
    {
        long _utcTicks = DateTimeOffset.UtcNow.Ticks;
        Action? _tick;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (period != TimeSpan.FromHours(6))
                return base.CreateTimer(callback, state, dueTime, period);
            _tick = () => callback(state);
            return base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        public void TickAfter(TimeSpan elapsed)
        {
            Interlocked.Add(ref _utcTicks, elapsed.Ticks);
            (_tick ?? throw new InvalidOperationException("The retention timer was not started."))();
        }
    }
}
