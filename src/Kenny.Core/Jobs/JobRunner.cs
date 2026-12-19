using System.Collections.Concurrent;
using Kenny.Core.Configuration;
using Kenny.Core.Escl;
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
    EsclClientFactory clients,
    ScanOperation scans,
    JobProcessor processor,
    Paperless.DocumentUploader uploader,
    ScanTimings timings,
    IOptionsMonitor<KennyOptions> options,
    TimeProvider time,
    ILogger<JobRunner> logger) : IHostedService, IDisposable
{
    static readonly TimeSpan RetentionCheck = TimeSpan.FromHours(6);

    readonly ConcurrentDictionary<string, RunningWork> _running = new();
    readonly SemaphoreSlim _processing = new(1, 1);
    readonly SemaphoreSlim _uploading = new(1, 1);
    readonly ConcurrentDictionary<string, SemaphoreSlim> _scannerLocks = new(StringComparer.OrdinalIgnoreCase);
    readonly CancellationTokenSource _stopping = new();
    Task _retention = Task.CompletedTask;

    /// <summary>Creates a job for <paramref name="user"/> and starts its first scan.</summary>
    public async Task<JobStart> StartAsync(string user, string scannerName, string presetId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var settings = options.CurrentValue;
        var scanner = settings.Scanners.FirstOrDefault(s => string.Equals(s.Name, scannerName, StringComparison.OrdinalIgnoreCase));
        if (scanner is null)
            return new JobStart(null, JobCommandResult.UnknownScanner);
        var preset = settings.Presets.FirstOrDefault(p => string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase));
        if (preset is null)
            return new JobStart(null, JobCommandResult.UnknownPreset);

        var now = time.GetUtcNow();
        var job = new Job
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
        await store.AddAsync(job, cancellationToken).ConfigureAwait(false);
        LogCreated(job.Id, user, scanner.Name, preset.Id);
        return new JobStart(job.Id, await ScanAsync(job.Id, ScanAction.Next, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Starts a scan of a job in the background. The job's row shows its progress and outcome.</summary>
    public async Task<JobCommandResult> ScanAsync(string jobId, ScanAction action, CancellationToken cancellationToken)
    {
        var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State != JobState.Scanning)
            return JobCommandResult.WrongState;
        if (action == ScanAction.Rescan && (job.Mode != ScanMode.PageByPage || job.Pages == 0))
            return JobCommandResult.NothingToRescan;
        var settings = options.CurrentValue;
        var scanner = settings.Scanners.FirstOrDefault(s => string.Equals(s.Name, job.Scanner, StringComparison.OrdinalIgnoreCase));
        if (scanner is null)
            return JobCommandResult.UnknownScanner;
        var preset = settings.Presets.FirstOrDefault(p => string.Equals(p.Id, job.Preset, StringComparison.OrdinalIgnoreCase));
        if (preset is null)
            return JobCommandResult.UnknownPreset;

        var run = new RunningWork(CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token));
        if (!_running.TryAdd(jobId, run))
        {
            run.Dispose();
            return JobCommandResult.ScanRunning;
        }
        try
        {
            await store.UpdateAsync(jobId, j =>
            {
                j.Scanning = true;
                j.ScanProblem = null;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _running.TryRemove(jobId, out _);
            run.Dispose();
            throw;
        }
        run.Task = Task.Run(() => RunScanAsync(job, scanner, preset, action, run.Cancellation.Token), CancellationToken.None);
        return JobCommandResult.Accepted;
    }

    /// <summary>Ends scanning; the job moves on to processing.</summary>
    public async Task<JobCommandResult> FinishScanningAsync(string jobId, CancellationToken cancellationToken)
    {
        var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State != JobState.Scanning)
            return JobCommandResult.WrongState;
        if (job.Scanning || _running.ContainsKey(jobId))
            return JobCommandResult.ScanRunning;
        if (folders.Pages(jobId).Count == 0)
            return JobCommandResult.NoPages;
        await store.UpdateAsync(jobId, j =>
        {
            j.State = JobState.Processing;
            j.Step = ProcessingStep.Waiting;
        }, cancellationToken).ConfigureAwait(false);
        LogFinished(jobId, job.Pages);
        StartProcessing(jobId);
        return JobCommandResult.Accepted;
    }

    /// <summary>Runs processing again for a failed job, from the scanned pages.</summary>
    public async Task<JobCommandResult> ProcessAgainAsync(string jobId, CancellationToken cancellationToken)
    {
        var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State != JobState.Failed || _running.ContainsKey(jobId))
            return JobCommandResult.WrongState;
        folders.DeleteProcessingFiles(jobId);
        await store.UpdateAsync(jobId, j =>
        {
            j.State = JobState.Processing;
            j.Step = ProcessingStep.Waiting;
            j.ProcessingProblem = null;
            j.MistralProblem = null;
            j.TextSource = null;
            j.AnalysisProblem = null;
            j.PromptVersion = null;
            j.UploadProblem = null;
            j.UploadDetail = null;
        }, cancellationToken).ConfigureAwait(false);
        StartProcessing(jobId);
        return JobCommandResult.Accepted;
    }

    /// <summary>
    /// Approves a job in review and uploads it in the background (docs/design.md, "Upload to Paperless").
    /// The caller has saved the draft and checked it; this only refuses a job without one.
    /// </summary>
    public async Task<JobCommandResult> UploadAsync(string jobId, CancellationToken cancellationToken)
    {
        var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State != JobState.Review || _running.ContainsKey(jobId))
            return JobCommandResult.WrongState;
        if (!folders.Exists(jobId, JobFolders.ReviewDraft))
            return JobCommandResult.InvalidDraft;
        await store.UpdateAsync(jobId, j =>
        {
            j.State = JobState.Uploading;
            j.UploadStep = UploadStep.Checking;
            j.UploadProblem = null;
            j.UploadDetail = null;
        }, cancellationToken).ConfigureAwait(false);
        LogUploadStarted(jobId);
        StartUpload(jobId);
        return JobCommandResult.Accepted;
    }

    /// <summary>Retries a failed upload where it stopped: it asks for a known task again and finishes a known document, never uploading twice.</summary>
    public async Task<JobCommandResult> RetryUploadAsync(string jobId, CancellationToken cancellationToken)
    {
        var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State != JobState.Failed || job.UploadProblem is null || _running.ContainsKey(jobId))
            return JobCommandResult.WrongState;
        var now = time.GetUtcNow();
        await store.UpdateAsync(jobId, j =>
        {
            j.State = j.PaperlessDocumentId is null ? JobState.Uploading : JobState.Finishing;
            j.UploadProblem = null;
            j.UploadDetail = null;
            // The wait for a pending task starts again.
            if (j.PaperlessTaskId is not null)
                j.PaperlessTaskSince = now;
        }, cancellationToken).ConfigureAwait(false);
        StartUpload(jobId);
        return JobCommandResult.Accepted;
    }

    /// <summary>Returns a failed upload to the review, to change values before the next try. Not after Paperless created the document.</summary>
    public async Task<JobCommandResult> BackToReviewAsync(string jobId, CancellationToken cancellationToken)
    {
        var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State != JobState.Failed || job.UploadProblem is null || job.PaperlessTaskId is not null
            || job.PaperlessDocumentId is not null || _running.ContainsKey(jobId))
            return JobCommandResult.WrongState;
        await store.UpdateAsync(jobId, j =>
        {
            j.State = JobState.Review;
            j.UploadProblem = null;
            j.UploadDetail = null;
        }, cancellationToken).ConfigureAwait(false);
        return JobCommandResult.Accepted;
    }

    /// <summary>Runs the AI step again on a job in review (paid); the OCR results are kept, the draft starts over.</summary>
    public async Task<JobCommandResult> AnalyseAgainAsync(string jobId, CancellationToken cancellationToken)
    {
        var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State != JobState.Review || _running.ContainsKey(jobId))
            return JobCommandResult.WrongState;
        folders.Remove(jobId, JobFolders.AiReply);
        folders.Remove(jobId, JobFolders.ReviewDraft);
        await store.UpdateAsync(jobId, j =>
        {
            j.State = JobState.Processing;
            j.Step = ProcessingStep.Waiting;
            j.AnalysisProblem = null;
            j.PromptVersion = null;
        }, cancellationToken).ConfigureAwait(false);
        StartProcessing(jobId);
        return JobCommandResult.Accepted;
    }

    void StartUpload(string jobId)
    {
        var run = new RunningWork(CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token));
        if (!_running.TryAdd(jobId, run))
        {
            run.Dispose();
            return;
        }
        run.Task = Task.Run(() => RunUploadAsync(jobId, run.Cancellation.Token), CancellationToken.None);
    }

    async Task RunUploadAsync(string jobId, CancellationToken cancellationToken)
    {
        try
        {
            await _uploading.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await uploader.UploadAsync(jobId, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _uploading.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A stop of kenny; the upload resumes at the next start where it stopped.
        }
        catch (Exception ex)
        {
            // The upload runs detached from any request, so this is the last place to record the failure.
            LogUploadError(ex, jobId);
            await store.UpdateAsync(jobId, j =>
            {
                j.State = JobState.Failed;
                j.UploadStep = null;
                j.UploadProblem = Paperless.PaperlessProblem.InvalidResponse;
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (_running.TryRemove(jobId, out var run))
                run.Dispose();
        }
    }

    void StartProcessing(string jobId)
    {
        var run = new RunningWork(CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token));
        if (!_running.TryAdd(jobId, run))
        {
            run.Dispose();
            return;
        }
        run.Task = Task.Run(() => RunProcessingAsync(jobId, run.Cancellation.Token), CancellationToken.None);
    }

    async Task RunProcessingAsync(string jobId, CancellationToken cancellationToken)
    {
        try
        {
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
            // Cancelled by the user or by a stop of kenny; a stop resumes the job at the next start.
        }
        catch (Exception ex)
        {
            LogProcessingError(ex, jobId);
        }
        finally
        {
            if (_running.TryRemove(jobId, out var run))
                run.Dispose();
        }
    }

    /// <summary>Discards a job: stops its scan (the eSCL job is cancelled too) and deletes its folder.</summary>
    public async Task<JobCommandResult> CancelAsync(string jobId, CancellationToken cancellationToken)
    {
        var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
            return JobCommandResult.NotFound;
        if (job.State is JobState.Done or JobState.Cancelled or JobState.Uploading or JobState.Finishing)
            return JobCommandResult.WrongState;
        if (_running.TryGetValue(jobId, out var run))
        {
            await run.Cancellation.CancelAsync().ConfigureAwait(false);
            await run.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        await store.UpdateAsync(jobId, j =>
        {
            j.State = JobState.Cancelled;
            j.Scanning = false;
        }, cancellationToken).ConfigureAwait(false);
        folders.Delete(jobId);
        LogCancelled(jobId, job.Pages);
        return JobCommandResult.Accepted;
    }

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
            LogScanError(ex, job.Id);
            outcome = new ScanOutcome(0, ScanProblem.Error);
        }

        // A stop of kenny is not the user's cancel: the job stays open and says it was interrupted.
        var problem = outcome.Problem == ScanProblem.Cancelled && _stopping.IsCancellationRequested ? ScanProblem.Interrupted : outcome.Problem;
        try
        {
            var pages = folders.Pages(job.Id).Count;
            await store.UpdateAsync(job.Id, j =>
            {
                j.Scanning = false;
                j.ScanProblem = problem;
                j.Pages = pages;
            }, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogScanError(ex, job.Id);
        }
        finally
        {
            if (_running.TryRemove(job.Id, out var run))
                run.Dispose();
        }
        var elapsed = (long)time.GetElapsedTime(started).TotalMilliseconds;
        LogScanEnded(job.Id, scanner.Name, outcome.Pages, problem, elapsed);
    }

    async Task<ScanOutcome> ScanWithScannerLockAsync(Job job, ScannerOptions scanner, PresetOptions preset, ScanAction action, CancellationToken cancellationToken)
    {
        var gate = _scannerLocks.GetOrAdd(scanner.Name, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(timings.BusyWait, cancellationToken).ConfigureAwait(false))
            return new ScanOutcome(0, ScanProblem.Busy);
        try
        {
            var number = action == ScanAction.Rescan ? job.Pages : job.Pages + 1;
            return await scans.RunAsync(clients.Create(scanner), ScanRequest.For(preset), async (page, ct) =>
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
            gate.Release();
        }
    }

    async Task IHostedService.StartAsync(CancellationToken cancellationToken)
    {
        folders.EnsureRoot();
        var database = Path.GetDirectoryName(Path.GetFullPath(options.CurrentValue.Jobs.Database));
        if (database is not null)
            Directory.CreateDirectory(database);
        if (await store.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false))
        {
            // The jobs of the old database are gone, so their folders are orphans.
            foreach (var folder in Directory.EnumerateDirectories(folders.Root).Where(f => JobFolders.IsValidId(Path.GetFileName(f))))
                Directory.Delete(folder, recursive: true);
            LogSchemaRecreated(KennyDb.SchemaVersion);
        }

        foreach (var job in await store.FindAsync(j => j.Scanning, cancellationToken).ConfigureAwait(false))
        {
            folders.RemoveTemporaryFiles(job.Id);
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
            folders.RemoveTemporaryFiles(job.Id);
            LogResumed(job.Id);
            StartProcessing(job.Id);
        }

        foreach (var job in await store.FindAsync(j => j.State == JobState.Uploading || j.State == JobState.Finishing, cancellationToken).ConfigureAwait(false))
        {
            LogUploadResumed(job.Id);
            StartUpload(job.Id);
        }

        await DeleteExpiredAsync(cancellationToken).ConfigureAwait(false);
        _retention = RetentionLoopAsync(_stopping.Token);
    }

    async Task IHostedService.StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        var running = _running.Values.Select(r => r.Task).Append(_retention);
        await Task.WhenAll(running).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    async Task RetentionLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(RetentionCheck, time);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                await DeleteExpiredAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // kenny is stopping.
        }
    }

    // Open jobs untouched for the retention period are discarded (decision 16).
    async Task DeleteExpiredAsync(CancellationToken cancellationToken)
    {
        var cutoff = time.GetUtcNow().AddDays(-options.CurrentValue.Jobs.RetentionDays);
        var expired = await store.FindAsync(j => j.State != JobState.Done && j.State != JobState.Cancelled && j.State != JobState.Processing
            && j.State != JobState.Uploading && j.State != JobState.Finishing && !j.Scanning, cancellationToken).ConfigureAwait(false);
        foreach (var job in expired.Where(j => j.Updated < cutoff))
        {
            await store.UpdateAsync(job.Id, j => j.State = JobState.Cancelled, cancellationToken).ConfigureAwait(false);
            folders.Delete(job.Id);
            LogExpired(job.Id, job.Pages);
        }
    }

    public void Dispose()
    {
        _stopping.Dispose();
        _processing.Dispose();
        _uploading.Dispose();
        foreach (var gate in _scannerLocks.Values)
            gate.Dispose();
    }

    sealed class RunningWork(CancellationTokenSource cancellation) : IDisposable
    {
        public CancellationTokenSource Cancellation { get; } = cancellation;
        public Task Task { get; set; } = Task.CompletedTask;
        public void Dispose() => Cancellation.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId} created by {User} on {Scanner} with preset {Preset}")]
    partial void LogCreated(string jobId, string user, string scanner, string preset);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: scan on {Scanner} ended with {Pages} new pages, problem {Problem}, after {ElapsedMs} ms")]
    partial void LogScanEnded(string jobId, string scanner, int pages, ScanProblem? problem, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {JobId}: scan failed unexpectedly")]
    partial void LogScanError(Exception exception, string jobId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: scanning finished with {Pages} pages")]
    partial void LogFinished(string jobId, int pages);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId} cancelled with {Pages} pages")]
    partial void LogCancelled(string jobId, int pages);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job {JobId}: scan interrupted by a restart, {Pages} pages kept")]
    partial void LogRecovered(string jobId, int pages);

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {JobId}: processing failed unexpectedly")]
    partial void LogProcessingError(Exception exception, string jobId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: approved, upload started")]
    partial void LogUploadStarted(string jobId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: upload resumed after a restart")]
    partial void LogUploadResumed(string jobId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {JobId}: upload failed unexpectedly")]
    partial void LogUploadError(Exception exception, string jobId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: processing resumed after a restart")]
    partial void LogResumed(string jobId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job store schema changed to version {Version}: database recreated, old jobs discarded (until migrations exist)")]
    partial void LogSchemaRecreated(int version);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId} deleted after the retention period, {Pages} pages")]
    partial void LogExpired(string jobId, int pages);
}
