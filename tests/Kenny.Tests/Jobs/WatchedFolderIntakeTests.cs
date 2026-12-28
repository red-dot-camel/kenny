using Kenny.Core.Access;
using Kenny.Core.Configuration;
using Kenny.Core.Jobs;
using Kenny.Core.Maintenance;

namespace Kenny.Tests.Jobs;

public sealed class WatchedFolderIntakeTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Settled_pdf_in_the_account_folder_enters_processing_once()
    {
        Tools.SkipUnlessPdfToolsAreInstalled();
        using var share = new TempFolder();
        await using var kenny = await Harness(share.Path).StartAsync();
        var account = Directory.CreateDirectory(Path.Combine(share.Path, "tester"));
        var source = Path.Combine(account.FullName, "document.pdf");
        await File.WriteAllBytesAsync(source, SyntheticPdf.Text(
            "Ein synthetisches PDF aus dem überwachten Ordner mit lesbarem Text."), Ct);
        var watcher = kenny.GetRequired<WatchedFolderIntake>();

        await watcher.PollOnceAsync(Ct);
        Assert.True(File.Exists(source));
        Assert.Equal(1, watcher.Status.Waiting);
        await Task.Delay(TimeSpan.FromMilliseconds(1100), Ct);
        await watcher.PollOnceAsync(Ct);

        var job = Assert.Single(await kenny.Store.FindAsync(_ => true, Ct));
        Assert.Equal("tester", job.User);
        Assert.Equal("document.pdf", job.OriginalFileName);
        Assert.Equal("Watched folder", job.Scanner);
        Assert.Single(Directory.EnumerateDirectories(Path.Combine(share.Path, "processed")));
        Assert.False(File.Exists(source));
        Assert.Equal(JobState.Review, (await kenny.WaitForProcessingAsync(job.Id)).State);
    }

    [Fact]
    public async Task A_non_pdf_moves_to_failed_without_creating_a_job()
    {
        using var share = new TempFolder();
        await using var kenny = await Harness(share.Path).StartAsync();
        var source = Path.Combine(share.Path, "scan.txt");
        await File.WriteAllTextAsync(source, "synthetic", Ct);
        var watcher = kenny.GetRequired<WatchedFolderIntake>();

        await watcher.PollOnceAsync(Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(1100), Ct);
        await watcher.PollOnceAsync(Ct);

        Assert.Empty(await kenny.Store.FindAsync(_ => true, Ct));
        Assert.False(File.Exists(source));
        Assert.Single(Directory.EnumerateFiles(Path.Combine(share.Path, "failed"), "*", SearchOption.AllDirectories));
        Assert.Equal(1, watcher.Status.Failed);
    }

    [Fact]
    public async Task A_file_for_an_unknown_account_stays_waiting()
    {
        using var share = new TempFolder();
        await using var kenny = await Harness(share.Path).StartAsync();
        var folder = Directory.CreateDirectory(Path.Combine(share.Path, "unknown-account"));
        var source = Path.Combine(folder.FullName, "document.txt");
        await File.WriteAllTextAsync(source, "synthetic", Ct);
        var watcher = kenny.GetRequired<WatchedFolderIntake>();

        await watcher.PollOnceAsync(Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(1100), Ct);
        await watcher.PollOnceAsync(Ct);

        Assert.True(File.Exists(source));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(share.Path, ".processing")));
        Assert.Equal(WatchedFolderState.Ready, watcher.Status.State);
        Assert.Equal(1, watcher.Status.Waiting);
    }

    [Fact]
    public async Task A_file_that_changes_again_is_not_claimed()
    {
        using var share = new TempFolder();
        await using var kenny = await Harness(share.Path).StartAsync();
        var source = Path.Combine(share.Path, "changing.txt");
        await File.WriteAllTextAsync(source, "first", Ct);
        var watcher = kenny.GetRequired<WatchedFolderIntake>();

        await watcher.PollOnceAsync(Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(600), Ct);
        await File.WriteAllTextAsync(source, "second", Ct);
        await watcher.PollOnceAsync(Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(600), Ct);
        await watcher.PollOnceAsync(Ct);

        Assert.True(File.Exists(source));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(share.Path, ".processing")));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(share.Path, "failed")));
    }

    [Fact]
    public async Task Symbolic_links_are_ignored()
    {
        using var share = new TempFolder();
        using var external = new TempFolder();
        await using var kenny = await Harness(share.Path).StartAsync();
        var target = Path.Combine(external.Path, "outside.txt");
        await File.WriteAllTextAsync(target, "synthetic", Ct);
        File.CreateSymbolicLink(Path.Combine(share.Path, "link.txt"), target);
        var watcher = kenny.GetRequired<WatchedFolderIntake>();

        await watcher.PollOnceAsync(Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(1100), Ct);
        await watcher.PollOnceAsync(Ct);

        Assert.True(File.Exists(target));
        Assert.Equal(0, watcher.Status.Waiting);
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(share.Path, ".processing")));
    }

    [Fact]
    public async Task A_restart_reconciles_a_committed_claim_without_a_second_job()
    {
        using var share = new TempFolder();
        await using var kenny = await Harness(share.Path).StartAsync();
        var id = JobFolders.NewId();
        kenny.Folders.Create(id);
        await kenny.Folders.WriteAsync(id, JobFolders.OriginalPdf, "%PDF synthetic"u8.ToArray(), Ct);
        await kenny.Store.AddAsync(new Job
        {
            Id = id,
            User = "tester",
            Scanner = "Watched folder",
            Preset = "pdf",
            Source = JobSource.Pdf,
            State = JobState.Review,
            Pages = 1,
            OriginalFileName = "claimed.pdf",
            OriginalSha256 = "a".PadRight(64, 'a'),
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        }, Ct);
        var claimed = Directory.CreateDirectory(
            Path.Combine(share.Path, ".processing", id, "tester"));
        await File.WriteAllBytesAsync(Path.Combine(claimed.FullName, "claimed.pdf"),
            "%PDF synthetic"u8.ToArray(), Ct);
        var watcher = kenny.GetRequired<WatchedFolderIntake>();

        await watcher.PollOnceAsync(Ct);

        Assert.Single(await kenny.Store.FindAsync(_ => true, Ct));
        Assert.Single(Directory.EnumerateFiles(
            Path.Combine(share.Path, "processed", id, "tester")));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(share.Path, ".processing")));
    }

    [Fact]
    public async Task A_restart_resumes_an_uncommitted_claim_under_its_existing_id()
    {
        Tools.SkipUnlessPdfToolsAreInstalled();
        using var share = new TempFolder();
        await using var kenny = await Harness(share.Path).StartAsync();
        var id = JobFolders.NewId();
        var claimed = Directory.CreateDirectory(
            Path.Combine(share.Path, ".processing", id, "tester"));
        await File.WriteAllBytesAsync(Path.Combine(claimed.FullName, "recovered.pdf"),
            SyntheticPdf.Text("Ein synthetisches PDF wird nach einem Neustart wiederaufgenommen."), Ct);

        await kenny.GetRequired<WatchedFolderIntake>().PollOnceAsync(Ct);

        var job = Assert.Single(await kenny.Store.FindAsync(_ => true, Ct));
        Assert.Equal(id, job.Id);
        Assert.Single(Directory.EnumerateFiles(Path.Combine(share.Path, "processed", id, "tester")));
        Assert.Equal(JobState.Review, (await kenny.WaitForProcessingAsync(id)).State);
    }

    [Fact]
    public async Task Old_processed_transport_copies_are_removed()
    {
        using var share = new TempFolder();
        await using var kenny = await Harness(share.Path).StartAsync();
        var processed = Directory.CreateDirectory(Path.Combine(
            share.Path, "processed", JobFolders.NewId(), "tester"));
        await File.WriteAllTextAsync(Path.Combine(processed.FullName, "old.txt"), "synthetic", Ct);
        Directory.SetLastWriteTimeUtc(processed.Parent!.FullName, DateTime.UtcNow.AddDays(-15));

        await kenny.GetRequired<WatchedFolderIntake>().PollOnceAsync(Ct);

        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(share.Path, "processed")));
    }

    [Fact]
    public async Task Committed_pdf_waits_for_maintenance_instead_of_losing_its_job_files()
    {
        Tools.SkipUnlessPdfToolsAreInstalled();
        await using var kenny = await Harness(Path.Combine(Path.GetTempPath(), JobFolders.NewId())).StartAsync();
        var bytes = SyntheticPdf.Text(
            "Ein synthetisches PDF das während der Wartung zuerst festgelegt wird.");
        await using var stream = new MemoryStream(bytes, writable: false);
        var maintenance = Assert.IsAssignableFrom<IDisposable>(
            kenny.GetRequired<OperationGate>().TryBeginMaintenance());

        PdfIntakeResult result;
        try
        {
            result = await kenny.PdfIntake.IntakeAsync(
                "tester", "maintenance.pdf", bytes.Length, stream, Ct);
            Assert.Null(result.Problem);
            Assert.Equal(JobState.Processing,
                (await kenny.Store.GetAsync(Assert.IsType<string>(result.JobId), Ct))?.State);
        }
        finally
        {
            maintenance.Dispose();
        }

        Assert.Equal(JobState.Review,
            (await kenny.WaitForProcessingAsync(result.JobId!)).State);
        Assert.True(kenny.Folders.Exists(result.JobId!, JobFolders.OriginalPdf));
    }

    static JobHarness Harness(string folder) => new(null, options =>
    {
        options.Mistral.DailyLimitUsd = 0;
        options.Context.File = JobHarness.ParityContext;
        options.Intake.Folder = folder;
        options.Intake.DefaultAccount = "tester";
        options.Intake.PollSeconds = 1;
        options.Intake.SettleSeconds = 1;
    });
}
