using System.Collections.Concurrent;
using System.Data.Common;
using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Documents;
using Kenny.Core.Escl;
using Kenny.Core.Maintenance;
using Kenny.Core.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Jobs;

/// <summary>
/// Runs jobs on the server, independent of any browser circuit (docs/design.md, "Architecture").
/// Each scanner runs one scan at a time; each job has at most one running scan or processing run, which <see cref="CancelAsync"/> stops.
/// Processing (enhancement, OCR) runs one job at a time, because it is heavy on the NAS's CPU.
/// On start it recovers jobs that a restart interrupted and deletes abandoned ones after the retention period.
/// </summary>
public sealed partial class JobRunner(
    JobStore store,
    JobFolders folders,
    ScannerBackendFactory scannerBackends,
    JobProcessor processor,
    ReviewDrafts drafts,
    ReviewDocumentFiler filer,
    ScanTimings timings,
    IOptionsMonitor<KennyOptions> options,
    OperationGate operationGate,
    ArchiveContextStore archiveContext,
    ScannerSettingsGate scannerSettingsGate,
    TrashCollector trash,
    TimeProvider time,
    ILogger<JobRunner> logger) : IHostedService, IDisposable
{
    static readonly TimeSpan RetentionCheck = TimeSpan.FromHours(6);
    readonly object _lifecycle = new();

    readonly ConcurrentDictionary<string, RunningWork> _running = new();
    readonly ConcurrentDictionary<string, RunningWork> _tagging = new();
    readonly SemaphoreSlim _processing = new(1, 1);
    readonly ConcurrentDictionary<string, SemaphoreSlim> _scannerLocks = new(StringComparer.OrdinalIgnoreCase);
    readonly CancellationTokenSource _stopping = new();
    Task _retention = Task.CompletedTask;
    bool _disposed;

    /// <summary>Persists a fully prepared PDF intake job and starts its existing processing pipeline.</summary>
    public async Task<Job> EnqueuePdfAsync(Job job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        await archiveContext.InitializeAfterResetAsync(cancellationToken).ConfigureAwait(false);
        var queued = await store.AddPdfAsync(job, cancellationToken).ConfigureAwait(false);
        StartProcessing(queued.Id);
        return queued;
    }

    /// <summary>Creates a job for <paramref name="user"/> and starts its first scan.</summary>
    public async Task<JobStart> StartAsync(string user, string scannerName, string presetId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        await archiveContext.InitializeAfterResetAsync(cancellationToken).ConfigureAwait(false);
        LogStartingCapture(scannerName, presetId);
        Job job;
        await scannerSettingsGate.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var settings = options.CurrentValue;
            var scanner = settings.Scanners.FirstOrDefault(s => string.Equals(s.Name, scannerName, StringComparison.OrdinalIgnoreCase));
            if (scanner is null)
            {
                LogUnknownCaptureScanner(scannerName);
                return new JobStart(null, JobCommandResult.UnknownScanner);
            }
            var preset = settings.Presets.FirstOrDefault(p => string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase));
            if (preset is null)
            {
                LogUnknownCapturePreset(presetId);
                return new JobStart(null, JobCommandResult.UnknownPreset);
            }

            var now = time.GetUtcNow();
            job = new Job
            {
                Id = JobFolders.NewId(),
                User = user,
                Scanner = scanner.Name,
                Preset = preset.Id,
                Mode = preset.Mode,
                State = JobState.Scanning,
                Created = now,
                Updated = now,
            };
            folders.Create(job.Id);
            await store.AddCaptureAsync(job, cancellationToken).ConfigureAwait(false);
            LogCreated(job.Id, scanner.Name, preset.Id);
        }
        finally
        {
            scannerSettingsGate.Semaphore.Release();
        }
        return new JobStart(job.Id, await ScanAsync(job.Id, ScanAction.Next, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Starts a scan of a job in the background. The job's row shows its progress and outcome.</summary>
    public Task<JobCommandResult> ScanAsync(string jobId, ScanAction action, CancellationToken cancellationToken) =>
        ScanCoreAsync(jobId, action, null, null, cancellationToken);

    /// <summary>Starts a scan only while the caller can access the job.</summary>
    public Task<JobCommandResult> ScanForAsync(
        string jobId, ScanAction action, SignedInUser? caller, JobAccess access, CancellationToken cancellationToken) =>
        ScanCoreAsync(jobId, action, caller, access ?? throw new ArgumentNullException(nameof(access)), cancellationToken);

    async Task<JobCommandResult> ScanCoreAsync(
        string jobId, ScanAction action, SignedInUser? caller, JobAccess? access, CancellationToken cancellationToken)
    {
        LogScanRequested(action, jobId);
        var job = access is null
            ? await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false)
            : await access.GetAsync(jobId, caller, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State != JobState.Scanning)
            return JobCommandResult.WrongState;
        if (job.Scanning)
            return JobCommandResult.ScanRunning;
        if (action == ScanAction.Rescan && (job.Mode != ScanMode.PageByPage || folders.Pages(jobId).Count == 0))
            return JobCommandResult.NothingToRescan;
        var settings = options.CurrentValue;
        var scanner = settings.Scanners.FirstOrDefault(s => string.Equals(s.Name, job.Scanner, StringComparison.OrdinalIgnoreCase));
        if (scanner is null)
            return JobCommandResult.UnknownScanner;
        var preset = settings.Presets.FirstOrDefault(p => string.Equals(p.Id, job.Preset, StringComparison.OrdinalIgnoreCase));
        if (preset is null)
            return JobCommandResult.UnknownPreset;

        var operation = await operationGate.EnterAsync(cancellationToken).ConfigureAwait(false);
        var run = new RunningWork(CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token), operation);
        if (!_running.TryAdd(jobId, run))
        {
            run.Dispose();
            return JobCommandResult.ScanRunning;
        }
        try
        {
            var (authorized, started) = await UpdateIfForAsync(jobId, j =>
            {
                if (j.State != JobState.Scanning || j.Scanning || run.Cancellation.IsCancellationRequested)
                    return false;
                j.Scanning = true;
                j.ScanProblem = null;
                return true;
            }, caller, access, cancellationToken).ConfigureAwait(false);
            if (!authorized)
            {
                _running.TryRemove(jobId, out _);
                run.Dispose();
                return JobCommandResult.NotFound;
            }
            if (started is null)
            {
                _running.TryRemove(jobId, out _);
                run.Dispose();
                return JobCommandResult.WrongState;
            }
        }
        catch
        {
            _running.TryRemove(jobId, out _);
            run.Dispose();
            throw;
        }
        run.Start(Task.Run(() => RunScanAsync(job, scanner, preset, action, run.Cancellation.Token), CancellationToken.None));
        return JobCommandResult.Accepted;
    }

    /// <summary>Ends scanning; the job moves on to processing.</summary>
    public Task<JobCommandResult> FinishScanningAsync(string jobId, CancellationToken cancellationToken) =>
        FinishScanningCoreAsync(jobId, null, null, cancellationToken);

    /// <summary>Finishes scanning only while the caller can access the job.</summary>
    public Task<JobCommandResult> FinishScanningForAsync(
        string jobId, SignedInUser? caller, JobAccess access, CancellationToken cancellationToken) =>
        FinishScanningCoreAsync(jobId, caller, access ?? throw new ArgumentNullException(nameof(access)), cancellationToken);

    async Task<JobCommandResult> FinishScanningCoreAsync(
        string jobId, SignedInUser? caller, JobAccess? access, CancellationToken cancellationToken)
    {
        LogFinishScanning(jobId);
        var job = access is null
            ? await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false)
            : await access.GetAsync(jobId, caller, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State != JobState.Scanning)
            return JobCommandResult.WrongState;
        if (job.Scanning || _running.ContainsKey(jobId))
            return JobCommandResult.ScanRunning;
        var pages = folders.Pages(jobId).Count;
        if (pages == 0)
            return JobCommandResult.NoPages;
        var (authorized, updated) = await UpdateIfForAsync(jobId, j =>
        {
            if (j.State != JobState.Scanning || j.Scanning || _running.ContainsKey(jobId))
                return false;
            QueueCapturedJob(j, pages);
            return true;
        }, caller, access, cancellationToken).ConfigureAwait(false);
        if (!authorized)
            return JobCommandResult.NotFound;
        if (updated is null)
            return JobCommandResult.WrongState;
        LogFinished(jobId, pages);
        StartProcessing(jobId);
        return JobCommandResult.Accepted;
    }

    /// <summary>Runs processing again for a failed job, from the scanned pages.</summary>
    public Task<JobCommandResult> ProcessAgainAsync(string jobId, CancellationToken cancellationToken) =>
        ProcessAgainCoreAsync(jobId, null, null, cancellationToken);

    /// <summary>Restarts failed processing only while the caller can access the job.</summary>
    public Task<JobCommandResult> ProcessAgainForAsync(
        string jobId, SignedInUser? caller, JobAccess access, CancellationToken cancellationToken) =>
        ProcessAgainCoreAsync(jobId, caller, access ?? throw new ArgumentNullException(nameof(access)), cancellationToken);

    async Task<JobCommandResult> ProcessAgainCoreAsync(
        string jobId, SignedInUser? caller, JobAccess? access, CancellationToken cancellationToken)
    {
        LogProcessAgain(jobId);
        var job = access is null
            ? await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false)
            : await access.GetAsync(jobId, caller, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State != JobState.Failed || _running.ContainsKey(jobId))
            return JobCommandResult.WrongState;
        var (authorized, updated) = await UpdateIfForAsync(jobId, j =>
        {
            if (j.State != JobState.Failed || _running.ContainsKey(jobId))
                return false;
            folders.DeleteProcessingFiles(jobId, preserveIntake: job.Source == JobSource.Pdf);
            j.State = JobState.Processing;
            j.Step = ProcessingStep.Waiting;
            j.ProcessingProblem = null;
            j.MistralProblem = null;
            j.TextSource = null;
            j.AnalysisProblem = null;
            j.PromptVersion = null;
            return true;
        }, caller, access, cancellationToken).ConfigureAwait(false);
        if (!authorized)
            return JobCommandResult.NotFound;
        if (updated is null)
            return JobCommandResult.WrongState;
        StartProcessing(jobId);
        return JobCommandResult.Accepted;
    }

    /// <summary>
    /// Accepts a reviewed job (docs/design.md, "Review screen"): it files the archive document, then becomes
    /// <see cref="JobState.Done"/> with the reviewer, time and document ID. A filing failure keeps the review recoverable.
    /// </summary>
    public async Task<JobCommandResult> AcceptAsync(string jobId, string reviewer, CancellationToken cancellationToken)
    {
        var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State != JobState.Review || _running.ContainsKey(jobId))
            return JobCommandResult.WrongState;
        var draft = await drafts.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        return draft is null
            ? JobCommandResult.InvalidDraft
            : await AcceptAsync(jobId, reviewer, draft.Revision, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Accepts only the draft revision the review browser loaded and validated.</summary>
    public async Task<JobCommandResult> AcceptAsync(
        string jobId,
        string reviewer,
        int expectedRevision,
        CancellationToken cancellationToken) =>
        await AcceptCoreAsync(jobId, reviewer, expectedRevision, null, null, cancellationToken).ConfigureAwait(false);

    internal Task<JobCommandResult> AcceptForAsync(
        string jobId, string reviewer, int expectedRevision, SignedInUser? caller, JobAccess access, CancellationToken cancellationToken) =>
        AcceptCoreAsync(jobId, reviewer, expectedRevision, caller, access, cancellationToken);

    async Task<JobCommandResult> AcceptCoreAsync(
        string jobId, string reviewer, int expectedRevision, SignedInUser? caller, JobAccess? access, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reviewer);
        LogAcceptanceRequested(jobId, expectedRevision);
        var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State != JobState.Review || _running.ContainsKey(jobId))
            return JobCommandResult.WrongState;
        return await drafts.AcceptIfCurrentAsync(jobId, expectedRevision, async draft =>
        {
            var now = time.GetUtcNow();
            try
            {
                if (access is not null)
                {
                    var locked = await access.WithLockedAccessAsync(jobId, caller, async (db, current) =>
                    {
                        if (current.State != JobState.Review || _running.ContainsKey(jobId))
                            return new LockedAcceptance(JobCommandResult.WrongState, 0);
                        var filed = await filer.FileWhileJobLockedAsync(current, draft, reviewer, now, cancellationToken)
                            .ConfigureAwait(false);
                        current.State = JobState.Done;
                        current.ReviewedBy = filed.ReviewedBy;
                        current.Reviewed = filed.ReviewedAt;
                        current.DocumentId = filed.DocumentId;
                        current.Updated = time.GetUtcNow();
                        db.Jobs.Update(current);
                        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        return new LockedAcceptance(JobCommandResult.Accepted, current.Pages);
                    }, cancellationToken).ConfigureAwait(false);
                    if (locked is null)
                        return JobCommandResult.NotFound;
                    if (locked.Result == JobCommandResult.Accepted)
                    {
                        store.NotifyChanged(jobId);
                        LogAccepted(jobId, locked.Pages);
                    }
                    return locked.Result;
                }
                var filing = await filer.FileAsync(job, draft, reviewer, now, cancellationToken).ConfigureAwait(false);
                var accepted = await store.UpdateIfAsync(jobId, j =>
                {
                    if (j.State != JobState.Review || _running.ContainsKey(jobId))
                        return false;
                    j.State = JobState.Done;
                    j.ReviewedBy = filing.ReviewedBy;
                    j.Reviewed = filing.ReviewedAt;
                    j.DocumentId = filing.DocumentId;
                    return true;
                }, cancellationToken).ConfigureAwait(false);
                if (accepted is null)
                    return JobCommandResult.WrongState;
                LogAccepted(jobId, accepted.Pages);
                return JobCommandResult.Accepted;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DbException or DbUpdateException)
            {
                LogFilingFailed(jobId, ex.GetType().Name);
                return JobCommandResult.FilingFailed;
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    sealed record LockedAcceptance(JobCommandResult Result, int Pages);

    /// <summary>Runs the AI step again on a job in review (paid); the OCR results are kept, the draft starts over.</summary>
    public Task<JobCommandResult> AnalyseAgainAsync(string jobId, CancellationToken cancellationToken) =>
        AnalyseAgainCoreAsync(jobId, null, null, cancellationToken);

    /// <summary>Restarts analysis only while the caller can access the review.</summary>
    public Task<JobCommandResult> AnalyseAgainForAsync(
        string jobId, SignedInUser? caller, JobAccess access, CancellationToken cancellationToken) =>
        AnalyseAgainCoreAsync(jobId, caller, access ?? throw new ArgumentNullException(nameof(access)), cancellationToken);

    async Task<JobCommandResult> AnalyseAgainCoreAsync(
        string jobId, SignedInUser? caller, JobAccess? access, CancellationToken cancellationToken)
    {
        var job = access is null
            ? await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false)
            : await access.GetAsync(jobId, caller, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (!AiProvider.Enabled(options.CurrentValue.Ai.Provider))
            return JobCommandResult.WrongState;
        if (job.State != JobState.Review || _running.ContainsKey(jobId) || IsTagging(jobId))
            return JobCommandResult.WrongState;
        var (authorized, updated) = await drafts.WithDraftGateAsync(jobId, () => UpdateIfForAsync(jobId, j =>
        {
            if (j.State != JobState.Review || _running.ContainsKey(jobId))
                return false;
            folders.Remove(jobId, JobFolders.AiReply);
            folders.Remove(jobId, JobFolders.AiTagReply);
            j.TagProblem = null;
            folders.Remove(jobId, JobFolders.ReviewDraft);
            j.State = JobState.Processing;
            j.Step = ProcessingStep.Waiting;
            j.AnalysisProblem = null;
            j.PromptVersion = null;
            return true;
        }, caller, access, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (!authorized)
            return JobCommandResult.NotFound;
        if (updated is null)
            return JobCommandResult.WrongState;
        StartProcessing(jobId);
        return JobCommandResult.Accepted;
    }

    async Task<(bool Authorized, Job? Job)> UpdateIfForAsync(
        string jobId, Func<Job, bool> change, SignedInUser? caller, JobAccess? access, CancellationToken cancellationToken) =>
        access is null
            ? (true, await store.UpdateIfAsync(jobId, change, cancellationToken).ConfigureAwait(false))
            : await store.UpdateIfForAsync(jobId, change, caller, access, cancellationToken).ConfigureAwait(false);

    /// <summary>True while <see cref="SuggestTagsAgainAsync"/> is at work on the job.</summary>
    public bool IsTagging(string jobId) => _tagging.ContainsKey(jobId);

    /// <summary>
    /// Runs only the tagging of a job in review again (paid), in the background. The draft is not touched: the review
    /// takes in what the run proposes.
    /// </summary>
    public async Task<JobCommandResult> SuggestTagsAgainAsync(string jobId, CancellationToken cancellationToken)
    {
        var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        return StartTagging(job);
    }

    /// <summary>Starts tagging only while the caller can access the review.</summary>
    public async Task<JobCommandResult> SuggestTagsAgainForAsync(
        string jobId, SignedInUser? caller, JobAccess access, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        var result = await access.WithLockedAccessAsync(jobId, caller,
            (_, job) => Task.FromResult(new GuardedCommand(StartTagging(job))), cancellationToken).ConfigureAwait(false);
        return result?.Result ?? JobCommandResult.NotFound;
    }

    sealed record GuardedCommand(JobCommandResult Result);

    JobCommandResult StartTagging(Job job)
    {
        var jobId = job.Id;
        if (!AiProvider.Enabled(options.CurrentValue.Ai.Provider)
            || job.State != JobState.Review || _running.ContainsKey(jobId) || !folders.Exists(jobId, JobFolders.AiReply)
            || operationGate.TryEnter() is not { } operation)
            return JobCommandResult.WrongState;
        var run = new RunningWork(CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token), operation);
        if (!_tagging.TryAdd(jobId, run))
        {
            run.Dispose();
            return JobCommandResult.WrongState;
        }
        run.Start(Task.Run(() => RunTaggingAsync(jobId, run.Cancellation.Token), CancellationToken.None));
        return JobCommandResult.Accepted;
    }

    async Task RunTaggingAsync(string jobId, CancellationToken cancellationToken)
    {
        // Lets the caller store the task before it can end.
        await Task.Yield();
        try
        {
            try
            {
                await processor.RetagAsync(jobId, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The job was discarded, or Kenny is stopping.
            }
            catch (Exception ex)
            {
                LogTaggingError(jobId, ex.GetType().Name);
                await store.UpdateAsync(jobId, j => j.TagProblem = AnalysisProblem.Unreachable, CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            _tagging.TryRemove(jobId, out var run);
            try
            {
                // Tells open reviews that the run is over.
                await store.UpdateAsync(jobId, _ => { }, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogTaggingError(jobId, ex.GetType().Name);
            }
            run?.Dispose();
        }
    }

    void StartProcessing(string jobId)
    {
        var operation = operationGate.TryEnter();
        var run = new RunningWork(CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token), operation);
        if (!_running.TryAdd(jobId, run))
        {
            run.Dispose();
            return;
        }
        run.Start(Task.Run(() => RunProcessingAsync(jobId, run.Cancellation.Token, operation is null),
            CancellationToken.None));
    }

    async Task RunProcessingAsync(string jobId, CancellationToken cancellationToken, bool waitForGate = false)
    {
        IDisposable? deferredOperation = null;
        try
        {
            if (waitForGate)
                deferredOperation = await operationGate.EnterAsync(cancellationToken).ConfigureAwait(false);
            if (!await store.IsProcessingUnderLockAsync(jobId, cancellationToken).ConfigureAwait(false))
                return;
            await _processing.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await processor.ProcessAsync(jobId, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _processing.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (!_stopping.IsCancellationRequested)
                await store.UpdateIfAsync(jobId, job =>
                {
                    if (job.State != JobState.Processing)
                        return false;
                    job.State = JobState.Failed;
                    job.ProcessingProblem = ProcessingProblem.Interrupted;
                    return true;
                }, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogProcessingError(jobId, ex.GetType().Name);
        }
        finally
        {
            deferredOperation?.Dispose();
            if (_running.TryRemove(jobId, out var run))
                run.Dispose();
        }
    }

    /// <summary>Discards a job: stops its scan (the eSCL job is cancelled too), deletes its folder and queues removal of an uploaded original.</summary>
    public async Task<JobCommandResult> CancelAsync(string jobId, CancellationToken cancellationToken)
    {
        LogCancellationRequested(jobId);
        var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State is JobState.Done or JobState.Cancelled)
            return JobCommandResult.WrongState;
        if (_running.TryGetValue(jobId, out var run))
        {
            await run.CancelAsync().ConfigureAwait(false);
            await run.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        if (_tagging.TryGetValue(jobId, out var tagging))
        {
            await tagging.CancelAsync().ConfigureAwait(false);
            await tagging.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        return await drafts.WithDraftGateAsync(jobId, async () =>
        {
            string? original = null;
            var cancelled = await store.UpdateIfAsync(jobId, j =>
            {
                if (j.State is JobState.Done or JobState.Cancelled)
                    return false;
                j.State = JobState.Cancelled;
                j.Scanning = false;
                original = j.OriginalSha256;
                j.OriginalSha256 = null;
                return true;
            }, cancellationToken).ConfigureAwait(false);
            if (cancelled is null)
                return JobCommandResult.WrongState;
            folders.Delete(jobId);
            await RemoveDiscardedOriginalAsync(original, cancellationToken).ConfigureAwait(false);
            LogCancelled(jobId, cancelled.Pages);
            return JobCommandResult.Accepted;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Discards a job only while the caller can access it.</summary>
    public async Task<JobCommandResult> CancelForAsync(
        string jobId, SignedInUser? caller, JobAccess access, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        LogCancellationRequested(jobId);
        while (true)
        {
            var cancellation = await access.WithLockedAccessAsync(jobId, caller, (_, job) =>
            {
                if (job.State is JobState.Done or JobState.Cancelled)
                    return Task.FromResult(new GuardedCancellation(JobCommandResult.WrongState, [], []));
                var work = new List<RunningWork>();
                var signals = new List<Task>();
                if (_running.TryGetValue(jobId, out var running))
                {
                    work.Add(running);
                    signals.Add(running.CancelAsync());
                }
                if (_tagging.TryGetValue(jobId, out var tagging))
                {
                    work.Add(tagging);
                    signals.Add(tagging.CancelAsync());
                }
                return Task.FromResult(new GuardedCancellation(null, work, signals));
            }, cancellationToken).ConfigureAwait(false);
            if (cancellation is null)
                return JobCommandResult.NotFound;
            if (cancellation.Refusal is { } refusal)
                return refusal;
            await Task.WhenAll(cancellation.Signals).WaitAsync(cancellationToken).ConfigureAwait(false);
            foreach (var work in cancellation.Work)
                await work.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            var retry = false;
            var result = await drafts.WithDraftGateAsync(jobId, async () =>
            {
                string? original = null;
                var (authorized, cancelled) = await store.UpdateIfForAsync(jobId, job =>
                {
                    if (job.State is JobState.Done or JobState.Cancelled)
                        return false;
                    if (_running.ContainsKey(jobId) || _tagging.ContainsKey(jobId))
                    {
                        retry = true;
                        return false;
                    }
                    job.State = JobState.Cancelled;
                    job.Scanning = false;
                    original = job.OriginalSha256;
                    job.OriginalSha256 = null;
                    return true;
                }, caller, access, cancellationToken).ConfigureAwait(false);
                if (!authorized)
                    return JobCommandResult.NotFound;
                if (cancelled is null)
                    return JobCommandResult.WrongState;
                folders.Delete(jobId);
                await RemoveDiscardedOriginalAsync(original, cancellationToken).ConfigureAwait(false);
                LogCancelled(jobId, cancelled.Pages);
                return JobCommandResult.Accepted;
            }, cancellationToken).ConfigureAwait(false);
            if (!retry)
                return result;
        }
    }

    /// <summary>
    /// Records an uploaded original of a discarded job and tries to delete it once the request is done. What cannot be
    /// deleted yet stays recorded for the next attempt, the next garbage collection or a restore.
    /// </summary>
    async Task RemoveDiscardedOriginalAsync(string? sha256, CancellationToken cancellationToken)
    {
        if (sha256 is null)
            return;
        await store.RecordOriginalRemovalAsync(sha256, cancellationToken).ConfigureAwait(false);
        _ = RemoveRecordedOriginalsAsync(_stopping.Token);
    }

    async Task RemoveRecordedOriginalsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await trash.RemoveLeftoversAsync(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // kenny is stopping.
        }
        catch (Exception ex)
        {
            LogOriginalRemovalFailed(ex.GetType().Name);
        }
    }

    sealed record GuardedCancellation(JobCommandResult? Refusal, List<RunningWork> Work, List<Task> Signals);

    async Task RunScanAsync(Job job, ScannerOptions scanner, PresetOptions preset, ScanAction action, CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        ScanOutcome outcome;
        try
        {
            outcome = await ScanWithScannerLockAsync(job, scanner, preset, action, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = new ScanOutcome(0, ScanProblem.Cancelled);
        }
        catch (Exception ex)
        {
            // The scan runs detached from any request, so this is the last place to record the failure.
            LogScanError(job.Id, ex.GetType().Name);
            outcome = new ScanOutcome(0, ScanProblem.Error);
        }

        // A stop of kenny is not the user's cancel: the job stays open and says it was interrupted.
        var problem = outcome.Problem == ScanProblem.Cancelled && _stopping.IsCancellationRequested ? ScanProblem.Interrupted : outcome.Problem;
        var queued = false;
        var released = false;
        try
        {
            int? pages;
            try
            {
                pages = folders.Pages(job.Id).Count;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                LogScanError(job.Id, ex.GetType().Name);
                problem = ScanProblem.Error;
                pages = null;
            }
            // A clean feeder batch is a whole document. A partial batch stays open for recovery.
            var complete = pages is not null && (job.Mode is ScanMode.Simplex or ScanMode.Duplex)
                && problem is null && outcome.Pages > 0;
            var updated = await store.UpdateIfAsync(job.Id, j =>
            {
                j.Scanning = false;
                j.ScanProblem = problem;
                if (pages is int count)
                {
                    j.Pages = count;
                    if (complete)
                        QueueCapturedJob(j, count);
                }
                return true;
            }, () =>
            {
                // Publish manual controls only after the old run is no longer blocking them.
                if (!complete)
                {
                    ReleaseWork(job.Id);
                    released = true;
                }
            }, CancellationToken.None).ConfigureAwait(false);
            queued = updated is { State: JobState.Processing };
            if (queued && pages is int count)
                LogFinished(job.Id, count);
        }
        catch (Exception ex)
        {
            LogScanError(job.Id, ex.GetType().Name);
        }
        finally
        {
            if (!queued && !released)
                ReleaseWork(job.Id);
        }
        var elapsed = (long)time.GetElapsedTime(started).TotalMilliseconds;
        LogScanEnded(job.Id, scanner.Name, outcome.Pages, problem, elapsed);
        if (queued)
            await RunProcessingAsync(job.Id, cancellationToken).ConfigureAwait(false);
    }

    static void QueueCapturedJob(Job job, int pages)
    {
        job.State = JobState.Processing;
        job.Step = ProcessingStep.Waiting;
        job.Pages = pages;
    }

    void ReleaseWork(string jobId)
    {
        if (_running.TryRemove(jobId, out var run))
            run.Dispose();
    }

    async Task<ScanOutcome> ScanWithScannerLockAsync(Job job, ScannerOptions scanner, PresetOptions preset, ScanAction action, CancellationToken cancellationToken)
    {
        var gate = _scannerLocks.GetOrAdd(scanner.Name, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(timings.BusyWait, cancellationToken).ConfigureAwait(false))
            return new ScanOutcome(0, ScanProblem.Busy);
        try
        {
            var pagesOnDisk = folders.Pages(job.Id).Count;
            var number = action == ScanAction.Rescan ? pagesOnDisk : pagesOnDisk + 1;
            var workingDirectory = folders.TemporaryDirectory(job.Id);
            try
            {
                return await scannerBackends.Create(scanner).RunAsync(scanner, ScanRequest.For(preset), workingDirectory, async (page, ct) =>
                {
                    var data = page.Data ?? throw new InvalidOperationException("A page without data.");
                    await folders.WritePageAsync(job.Id, number, data, page.ContentType, ct).ConfigureAwait(false);
                    number++;
                    var pages = folders.Pages(job.Id).Count;
                    await store.UpdateAsync(job.Id, j => j.Pages = pages, ct).ConfigureAwait(false);
                }, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                if (Directory.Exists(workingDirectory))
                    Directory.Delete(workingDirectory, recursive: true);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    async Task IHostedService.StartAsync(CancellationToken cancellationToken)
    {
        folders.EnsureRoot();
        await CleanUpAsync(startup: true, cancellationToken).ConfigureAwait(false);

        foreach (var job in await store.FindAsync(j => j.Scanning, cancellationToken).ConfigureAwait(false))
        {
            var pages = folders.Pages(job.Id).Count;
            await store.UpdateAsync(job.Id, j =>
            {
                j.Scanning = false;
                j.ScanProblem = ScanProblem.Interrupted;
                j.Pages = pages;
            }, cancellationToken).ConfigureAwait(false);
            LogRecovered(job.Id, pages);
        }

        foreach (var job in await store.FindAsync(j => j.State == JobState.Processing, cancellationToken).ConfigureAwait(false))
        {
            LogResumed(job.Id);
            StartProcessing(job.Id);
        }

        _retention = RetentionLoopAsync(_stopping.Token);
    }

    async Task IHostedService.StopAsync(CancellationToken cancellationToken)
    {
        lock (_lifecycle)
        {
            if (_disposed)
                return;
            _stopping.Cancel();
        }
        var running = _running.Values.Concat(_tagging.Values).Select(r => r.Task).Append(_retention);
        await Task.WhenAll(running).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    async Task RetentionLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(RetentionCheck, time);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await CleanUpAsync(startup: false, cancellationToken).ConfigureAwait(false);
                await RemoveRecordedOriginalsAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // kenny is stopping.
        }
    }

    async Task CleanUpAsync(bool startup, CancellationToken cancellationToken)
    {
        using var operation = await operationGate.EnterAsync(cancellationToken).ConfigureAwait(false);
        var cutoff = time.GetUtcNow().AddDays(-options.CurrentValue.Jobs.RetentionDays);
        var candidates = await store.FindAsync(j => j.State != JobState.Cancelled
            && (startup || (j.Updated < cutoff && !j.Scanning && j.State != JobState.Processing)), cancellationToken).ConfigureAwait(false);
        foreach (var job in candidates)
        {
            Task<Job?> CleanJobAsync() => store.UpdateIfAsync(job.Id, current =>
            {
                if (current.State != job.State || _running.ContainsKey(job.Id) || IsTagging(job.Id)
                    || (!startup && (current.Scanning || current.Updated >= cutoff)))
                    return false;

                folders.RemoveTemporaryFiles(job.Id);
                if (current.State is JobState.Done or JobState.Processing || current.Updated >= cutoff
                    || folders.HasCapturedWork(job.Id))
                    return false;

                folders.Delete(job.Id);
                current.State = JobState.Cancelled;
                current.Scanning = false;
                current.Pages = 0;
                return true;
            }, cancellationToken);

            try
            {
                var expired = job.State == JobState.Review
                    ? await drafts.WithDraftGateAsync(job.Id, CleanJobAsync, cancellationToken).ConfigureAwait(false)
                    : await CleanJobAsync().ConfigureAwait(false);
                if (expired is not null)
                    LogExpired(job.Id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogCleanupFailed(job.Id, ex.GetType().Name);
            }
        }
    }

    public void Dispose()
    {
        lock (_lifecycle)
        {
            if (_disposed)
                return;
            _disposed = true;
            _stopping.Cancel();
            _stopping.Dispose();
            _processing.Dispose();
            foreach (var gate in _scannerLocks.Values)
                gate.Dispose();
        }
    }

    sealed class RunningWork(CancellationTokenSource cancellation, IDisposable? operation) : IDisposable
    {
        readonly TaskCompletionSource<Task> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly Lock _sync = new();
        bool _disposed;
        public CancellationTokenSource Cancellation { get; } = cancellation;
        public Task Task => _started.Task.Unwrap();
        public void Start(Task task) => _started.TrySetResult(task);
        public Task CancelAsync()
        {
            lock (_sync)
                return _disposed ? System.Threading.Tasks.Task.CompletedTask : Cancellation.CancelAsync();
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                    return;
                _disposed = true;
                _started.TrySetResult(System.Threading.Tasks.Task.CompletedTask);
                Cancellation.Dispose();
                operation?.Dispose();
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {JobId}: tagging failed unexpectedly ({ErrorType})")]
    partial void LogTaggingError(string jobId, string errorType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId} created on {Scanner} with preset {Preset}")]
    partial void LogCreated(string jobId, string scanner, string preset);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: scan on {Scanner} ended with {Pages} new pages, problem {Problem}, after {ElapsedMs} ms")]
    partial void LogScanEnded(string jobId, string scanner, int pages, ScanProblem? problem, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {JobId}: scan failed unexpectedly ({ErrorType})")]
    partial void LogScanError(string jobId, string errorType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: scanning finished with {Pages} pages")]
    partial void LogFinished(string jobId, int pages);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId} cancelled with {Pages} pages")]
    partial void LogCancelled(string jobId, int pages);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job {JobId}: scan interrupted by a restart, {Pages} pages kept")]
    partial void LogRecovered(string jobId, int pages);

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {JobId}: processing failed unexpectedly ({ErrorType})")]
    partial void LogProcessingError(string jobId, string errorType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: accepted, {Pages} pages")]
    partial void LogAccepted(string jobId, int pages);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not file the accepted review for job {JobId} ({Failure})")]
    partial void LogFilingFailed(string jobId, string failure);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: processing resumed after a restart")]
    partial void LogResumed(string jobId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Empty job {JobId} deleted after the retention period")]
    partial void LogExpired(string jobId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remove recorded originals: {ErrorType}")]
    partial void LogOriginalRemovalFailed(string errorType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not clean job {JobId}: {ErrorType}")]
    partial void LogCleanupFailed(string jobId, string errorType);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Starting capture on scanner {Scanner} with preset {Preset}")]
    partial void LogStartingCapture(string scanner, string preset);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Capture refused: scanner {Scanner} is not configured")]
    partial void LogUnknownCaptureScanner(string scanner);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Capture refused: preset {Preset} is not configured")]
    partial void LogUnknownCapturePreset(string preset);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Scan action {Action} requested for job {JobId}")]
    partial void LogScanRequested(ScanAction action, string jobId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Finish scanning requested for job {JobId}")]
    partial void LogFinishScanning(string jobId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Processing retry requested for job {JobId}")]
    partial void LogProcessAgain(string jobId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Acceptance requested for job {JobId} at revision {Revision}")]
    partial void LogAcceptanceRequested(string jobId, int revision);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Cancellation requested for job {JobId}")]
    partial void LogCancellationRequested(string jobId);
}
