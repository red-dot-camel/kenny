using System.Data.Common;
using Kenny.Core.Access;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Maintenance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Jobs;

/// <summary>Claims settled PDFs from an external share and feeds them through the normal PDF intake.</summary>
public sealed partial class WatchedFolderIntake(
    IOptionsMonitor<KennyOptions> options,
    AccountService accounts,
    PdfIntake intake,
    JobStore jobs,
    JobFolders jobFolders,
    OperationGate operationGate,
    TimeProvider time,
    ILogger<WatchedFolderIntake> logger) : BackgroundService
{
    const string ProcessingFolder = ".processing";
    const string ProcessedFolder = "processed";
    const string FailedFolder = "failed";

    static readonly string[] ReservedFolders =
        [ProcessingFolder, ProcessedFolder, FailedFolder, "@eaDir", "#recycle", "#snapshot"];

    readonly Dictionary<string, Observation> _observed = new(StringComparer.Ordinal);
    readonly object _sync = new();
    WatchedFolderStatus _status = new(WatchedFolderState.Disabled, 0, 0, null);

    /// <summary>Current operational status; paths and file names are deliberately absent.</summary>
    public WatchedFolderStatus Status
    {
        get
        {
            lock (_sync)
                return _status;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            await PollOnceAsync(stoppingToken).ConfigureAwait(false);
            var seconds = Math.Max(1, options.CurrentValue.Intake.PollSeconds);
            await Task.Delay(TimeSpan.FromSeconds(seconds), time, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>Runs one poll. Exposed to the test assembly, while production is driven by the hosted loop.</summary>
    internal async Task PollOnceAsync(CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        if (string.IsNullOrWhiteSpace(settings.Intake.Folder))
        {
            _observed.Clear();
            SetStatus(WatchedFolderState.Disabled, 0, 0);
            return;
        }

        if (string.IsNullOrWhiteSpace(settings.Intake.DefaultAccount))
        {
            SetStatus(WatchedFolderState.Unavailable, 0, 0);
            return;
        }

        SetStatus(WatchedFolderState.Starting, Status.Waiting, Status.Failed);
        using var operation = await operationGate.EnterBackgroundAsync(cancellationToken).ConfigureAwait(false);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, operation.CancellationToken);
        try
        {
            var intake = settings.Intake;
            var root = Path.GetFullPath(intake.Folder);
            if (!Directory.Exists(root))
                throw new DirectoryNotFoundException("The watched-folder mount is unavailable.");
            StoragePathSafety.CheckAncestors(root);
            var processing = EnsureReserved(root, ProcessingFolder);
            var processed = EnsureReserved(root, ProcessedFolder);
            var failed = EnsureReserved(root, FailedFolder);
            await ProbeWritableAsync(processing, linked.Token).ConfigureAwait(false);
            var users = await accounts.ListAsync(linked.Token).ConfigureAwait(false);

            await RecoverClaimsAsync(processing, processed, failed, users, linked.Token).ConfigureAwait(false);
            await ClaimSettledFilesAsync(root, processing, users, intake, linked.Token).ConfigureAwait(false);
            CleanProcessed(processed, time.GetUtcNow().AddDays(-settings.Jobs.RetentionDays));

            var waiting = CountWaiting(root) + CountFiles(processing);
            var rejected = CountFiles(failed);
            SetStatus(WatchedFolderState.Ready, waiting, rejected);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            SetStatus(WatchedFolderState.Starting, Status.Waiting, Status.Failed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or DbException or DbUpdateException)
        {
            SetStatus(WatchedFolderState.Unavailable, Status.Waiting, Status.Failed);
            LogPollFailed(exception.GetType().Name);
        }
    }

    async Task RecoverClaimsAsync(string processing, string processed, string failed, IReadOnlyList<AccountSummary> users,
        CancellationToken cancellationToken)
    {
        foreach (var claim in Directory.EnumerateDirectories(processing).Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!JobFolders.IsValidId(Path.GetFileName(claim)))
                continue;
            if (!TryClaimFile(claim, out var owner, out var file))
            {
                RemoveEmptyClaim(claim);
                continue;
            }
            var jobId = Path.GetFileName(claim);
            var job = await jobs.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
            if (job is not null)
            {
                if (jobFolders.Exists(jobId, JobFolders.OriginalPdf))
                    MoveClaim(claim, processed, jobId);
                else
                    LogIncompleteRecovery(jobId);
                continue;
            }
            if (FindOwner(users, owner) is not { } account)
                continue;
            jobFolders.Delete(jobId);
            await IntakeClaimAsync(claim, file, account.Username, jobId, processed, failed, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    async Task ClaimSettledFilesAsync(
        string root, string processing, IReadOnlyList<AccountSummary> users, IntakeOptions settings,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var candidates = Candidates(root, settings.DefaultAccount).ToList();
        var paths = candidates.Select(candidate => candidate.Path).ToHashSet(StringComparer.Ordinal);
        foreach (var stale in _observed.Keys.Where(path => !paths.Contains(path)).ToList())
            _observed.Remove(stale);

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FindOwner(users, candidate.Owner) is not { } account)
                continue;
            var file = new FileInfo(candidate.Path);
            if (!file.Exists || file.LinkTarget is not null
                || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                continue;
            var observed = new FileStamp(file.Length, file.LastWriteTimeUtc);
            if (!_observed.TryGetValue(candidate.Path, out var previous) || previous.Stamp != observed)
            {
                _observed[candidate.Path] = new Observation(observed, now);
                continue;
            }
            if (now - previous.Seen < TimeSpan.FromSeconds(settings.SettleSeconds))
                continue;

            var jobId = JobFolders.NewId();
            var ownerFolder = Path.Combine(processing, jobId, account.Username);
            Directory.CreateDirectory(ownerFolder);
            var target = Path.Combine(ownerFolder, Path.GetFileName(candidate.Path));
            File.Move(candidate.Path, target);
            _observed.Remove(candidate.Path);
            var claim = Path.GetDirectoryName(ownerFolder)!;
            await IntakeClaimAsync(claim, target, account.Username, jobId, EnsureReserved(root, ProcessedFolder),
                    EnsureReserved(root, FailedFolder), cancellationToken)
                .ConfigureAwait(false);
        }
    }

    async Task IntakeClaimAsync(
        string claim, string sourcePath, string owner, string jobId, string processed, string failed,
        CancellationToken cancellationToken)
    {
        PdfIntakeResult result;
        await using (var source = new FileStream(sourcePath, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.Read | FileShare.Delete,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
        }))
        {
            result = await intake.IntakeAsync(owner, Path.GetFileName(sourcePath), source.Length, source, jobId,
                "Watched folder", cancellationToken).ConfigureAwait(false);
        }
        if (result.Problem is null)
        {
            MoveClaim(claim, processed, jobId);
            return;
        }
        if (result.Problem is not PdfIntakeProblem.ToolMissing and not PdfIntakeProblem.Error)
            MoveClaim(claim, failed, jobId);
    }

    void MoveClaim(string claim, string destination, string jobId)
    {
        var target = Path.Combine(destination, jobId);
        if (Directory.Exists(target))
            throw new IOException("A watched-folder claim destination already exists.");
        Directory.Move(claim, target);
        Directory.SetLastWriteTimeUtc(target, time.GetUtcNow().UtcDateTime);
    }

    static bool TryClaimFile(string claim, out string owner, out string file)
    {
        owner = "";
        file = "";
        if (!Directory.Exists(claim) || new FileInfo(claim).LinkTarget is not null)
            return false;
        var owners = Directory.EnumerateDirectories(claim).ToList();
        if (owners.Count != 1 || new FileInfo(owners[0]).LinkTarget is not null
            || !AccountService.IsUsername(Path.GetFileName(owners[0])))
            return false;
        var files = Directory.EnumerateFiles(owners[0]).ToList();
        if (files.Count != 1 || new FileInfo(files[0]).LinkTarget is not null)
            return false;
        owner = Path.GetFileName(owners[0]);
        file = files[0];
        return true;
    }

    static void RemoveEmptyClaim(string claim)
    {
        if (!Directory.EnumerateFileSystemEntries(claim).Any())
            Directory.Delete(claim);
        else if (Directory.EnumerateDirectories(claim).SingleOrDefault() is { } owner
            && !Directory.EnumerateFileSystemEntries(owner).Any())
            Directory.Delete(claim, recursive: true);
    }

    static string EnsureReserved(string root, string name)
    {
        var path = Path.Combine(root, name);
        if (Directory.Exists(path))
        {
            if (new FileInfo(path).LinkTarget is not null
                || (File.GetAttributes(path) & FileAttributes.Directory) == 0)
                throw new IOException("A watched-folder control path is not a directory.");
            return path;
        }

        if (File.Exists(path))
            throw new IOException("A watched-folder control path is a file.");
        Directory.CreateDirectory(path);
        return path;
    }

    static async Task ProbeWritableAsync(string folder, CancellationToken cancellationToken)
    {
        var path = Path.Combine(folder, $".probe-{Guid.NewGuid():N}");
        await using var file = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose,
        });
        await file.WriteAsync(new byte[1], cancellationToken).ConfigureAwait(false);
        await file.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    static IEnumerable<Candidate> Candidates(string root, string defaultAccount)
    {
        foreach (var file in Directory.EnumerateFiles(root))
            if (!Ignored(Path.GetFileName(file)))
                yield return new Candidate(file, defaultAccount);
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(folder);
            if (IgnoredFolder(name) || new FileInfo(folder).LinkTarget is not null)
                continue;
            foreach (var file in Directory.EnumerateFiles(folder))
                if (!Ignored(Path.GetFileName(file)))
                    yield return new Candidate(file, name);
        }
    }

    static bool Ignored(string name) =>
        name.StartsWith('.') || name.StartsWith("~$", StringComparison.Ordinal);

    static bool IgnoredFolder(string name) =>
        Ignored(name) || ReservedFolders.Contains(name, StringComparer.OrdinalIgnoreCase);

    static AccountSummary? FindOwner(IReadOnlyList<AccountSummary> users, string username) =>
        users.FirstOrDefault(user => !user.Disabled
            && string.Equals(user.Username, username.Trim(), StringComparison.OrdinalIgnoreCase));

    static int CountWaiting(string root)
    {
        var count = 0;
        foreach (var file in Directory.EnumerateFiles(root))
            if (!Ignored(Path.GetFileName(file)) && new FileInfo(file).LinkTarget is null)
                count++;
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(folder);
            if (IgnoredFolder(name) || new FileInfo(folder).LinkTarget is not null)
                continue;
            count += Directory.EnumerateFiles(folder).Count(file => !Ignored(Path.GetFileName(file))
                && new FileInfo(file).LinkTarget is null);
        }
        return count;
    }

    static int CountFiles(string folder) =>
        CountFiles(new Queue<string>([folder]));

    static int CountFiles(Queue<string> folders)
    {
        var count = 0;
        while (folders.TryDequeue(out var folder))
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    continue;
                if ((attributes & FileAttributes.Directory) != 0)
                    folders.Enqueue(entry);
                else
                    count++;
            }
        }
        return count;
    }

    static void CleanProcessed(string processed, DateTimeOffset cutoff)
    {
        foreach (var claim in Directory.EnumerateDirectories(processed))
        {
            if (new FileInfo(claim).LinkTarget is not null)
                continue;
            if (Directory.GetLastWriteTimeUtc(claim) >= cutoff.UtcDateTime)
                continue;
            StoragePathSafety.CheckDirectoryTree(claim);
            Directory.Delete(claim, recursive: true);
        }
    }

    void SetStatus(WatchedFolderState state, int waiting, int failed)
    {
        lock (_sync)
            _status = new(state, waiting, failed, state == WatchedFolderState.Disabled ? null : time.GetUtcNow());
    }

    sealed record Candidate(string Path, string Owner);
    readonly record struct FileStamp(long Length, DateTime LastWrite);
    sealed record Observation(FileStamp Stamp, DateTimeOffset Seen);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Watched-folder poll failed ({ErrorType}); it will retry")]
    partial void LogPollFailed(string errorType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Watched-folder job {JobId} was committed without its private original; the claim is retained")]
    partial void LogIncompleteRecovery(string jobId);
}
