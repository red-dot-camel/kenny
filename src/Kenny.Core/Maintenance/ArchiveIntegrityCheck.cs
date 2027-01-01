using System.Data;
using System.Security;
using System.Security.Cryptography;
using Kenny.Core.Access;
using Kenny.Core.Archive;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Kenny.Core.Maintenance;

/// <summary>Runs a read-only comparison of archive references and their stored files for an administrator.</summary>
public sealed partial class ArchiveIntegrityCheck(
    IDbContextFactory<KennyDb> databases,
    DatabaseLeaseAccessor leaseAccessor,
    AccountService accounts,
    OperationGate operationGate,
    ArchiveBlobStore blobs,
    JobFolders folders,
    TimeProvider time,
    ILogger<ArchiveIntegrityCheck> logger)
{
    public enum Status
    {
        /// <summary>The complete inspection ran and its findings are available.</summary>
        Completed,

        /// <summary>The inspection did not run because Kenny could not safely exclude concurrent work.</summary>
        Busy,

        /// <summary>The inspection stopped before a complete result could be produced.</summary>
        Failed,
    }

    /// <summary>Categories of read-only observations about archive references and stored files.</summary>
    public enum FindingKind
    {
        MissingJobPage,
        PendingPagePublication,
        MissingOriginal,
        MissingDerivative,
        DigestMismatch,
        InvalidDigest,
        InvalidPageCount,
        UnreferencedOriginal,
        UnreferencedJobFolder,
    }

    /// <summary>A finding identified by its document, job or content digest.</summary>
    public sealed record Finding(
        FindingKind Kind,
        string ReferenceId,
        DocumentAssetKind? AssetKind = null,
        int? Count = null);

    /// <summary>The outcome and findings from one integrity inspection.</summary>
    public sealed record Result(
        Status Status,
        int CheckedBlobs,
        int CheckedJobs,
        IReadOnlyList<Finding> Findings);

    sealed record BlobReference(DocumentAssetKind Kind, string Digest, string RecordId);
    sealed record JobReference(string Id, int Pages, string? OriginalSha256);
    sealed record ArchiveSnapshot(
        BlobReference[] Assets,
        JobReference[] Jobs,
        HashSet<string> PendingOriginalRemovals,
        HashSet<string> PendingJobFolderRemovals);

    /// <summary>Checks an archive for the current administrator; returns null when the caller is not an administrator.</summary>
    public async Task<Result?> CheckAsync(SignedInUser? caller, CancellationToken cancellationToken)
    {
        if (caller is null
            || await accounts.CurrentAsync(caller.Id, caller.SecurityStamp, cancellationToken).ConfigureAwait(false)
                is not { IsAdmin: true })
            return null;

        using var operation = await operationGate.BeginMaintenanceAsync(
            TimeSpan.FromSeconds(10), time, cancellationToken).ConfigureAwait(false);
        if (operation is null)
            return new(Status.Busy, 0, 0, []);

        if (await accounts.CurrentAsync(caller.Id, caller.SecurityStamp, cancellationToken).ConfigureAwait(false)
            is not { IsAdmin: true })
            return null;

        var lease = leaseAccessor.Current;
        try
        {
            if (!await lease.TryResetLockAsync(cancellationToken).ConfigureAwait(false))
                return new(Status.Busy, 0, 0, []);
            try
            {
                var started = time.GetTimestamp();
                var result = await InspectAsync(cancellationToken).ConfigureAwait(false);
                if (logger.IsEnabled(LogLevel.Information))
                {
                    var elapsedMs = (long)time.GetElapsedTime(started).TotalMilliseconds;
                    LogCompleted(result.CheckedBlobs, result.CheckedJobs, result.Findings.Count,
                        elapsedMs);
                }
                return result;
            }
            finally
            {
                await lease.ReleaseResetLockAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or SecurityException or InvalidDataException or InvalidOperationException
            or ArgumentException or OverflowException or DbUpdateException or NpgsqlException
            or CryptographicException)
        {
            LogFailed(exception.GetType().Name);
            return new(Status.Failed, 0, 0, []);
        }
    }

    async Task<Result> InspectAsync(CancellationToken cancellationToken)
    {
        var snapshot = await ReadSnapshotAsync(cancellationToken).ConfigureAwait(false);
        var assets = snapshot.Assets;
        var jobs = snapshot.Jobs;
        var pendingRemovals = snapshot.PendingOriginalRemovals;
        var pendingJobFolders = snapshot.PendingJobFolderRemovals;

        var references = assets.ToList();
        foreach (var job in jobs)
        {
            if (job.OriginalSha256 is { } digest)
                references.Add(new BlobReference(DocumentAssetKind.Original, digest, job.Id));
        }
        var findings = new List<Finding>();
        var referencedOriginals = references
            .Where(reference => reference.Kind == DocumentAssetKind.Original && IsDigest(reference.Digest))
            .Select(reference => reference.Digest)
            .ToHashSet(StringComparer.Ordinal);
        var checkedBlobs = 0;

        foreach (var group in references.GroupBy(reference => (reference.Kind, reference.Digest)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            checkedBlobs++;
            var referencesForBlob = group.ToArray();
            if (!IsDigest(group.Key.Digest))
            {
                foreach (var reference in referencesForBlob)
                    findings.Add(new(FindingKind.InvalidDigest, reference.RecordId, reference.Kind));
                continue;
            }

            var problem = await VerifyBlobAsync(group.Key.Kind, group.Key.Digest, cancellationToken)
                .ConfigureAwait(false);
            if (problem is null)
                continue;
            foreach (var reference in referencesForBlob)
                findings.Add(new(problem.Value, reference.RecordId, reference.Kind));
        }

        var checkedJobs = jobs.Length;
        foreach (var job in jobs.Where(job => job.Pages != 0))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (job.Pages < 0)
            {
                findings.Add(new(FindingKind.InvalidPageCount, job.Id, Count: job.Pages));
                continue;
            }

            var (pageNumbers, pendingPublication) = folders.InspectPages(job.Id);
            if (pendingPublication)
            {
                findings.Add(new(FindingKind.PendingPagePublication, job.Id));
                continue;
            }
            var storedPages = pageNumbers.Count(number => number > 0 && number <= job.Pages);
            var missingPages = job.Pages - storedPages;
            if (missingPages > 0)
                findings.Add(new(FindingKind.MissingJobPage, job.Id, Count: missingPages));
        }

        foreach (var digest in blobs.OriginalDigests())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!referencedOriginals.Contains(digest) && !pendingRemovals.Contains(digest))
                findings.Add(new(FindingKind.UnreferencedOriginal, digest));
        }

        var jobIds = jobs.Select(job => job.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var jobId in folders.StoredJobIds())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!jobIds.Contains(jobId) && !pendingJobFolders.Contains(jobId))
                findings.Add(new(FindingKind.UnreferencedJobFolder, jobId));
        }

        return new(Status.Completed, checkedBlobs, checkedJobs,
            findings.OrderBy(finding => finding.Kind).ThenBy(finding => finding.ReferenceId, StringComparer.Ordinal).ToArray());
    }

    async Task<ArchiveSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        var assets = await db.Set<DocumentAsset>().AsNoTracking()
            .Select(asset => new BlobReference(asset.Kind, asset.Sha256, asset.DocumentId.ToString()))
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var jobs = await db.Jobs.AsNoTracking()
            .Select(job => new JobReference(job.Id, job.Pages, job.OriginalSha256))
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var pendingRemovals = await db.PendingRemovals.AsNoTracking()
            .Where(item => item.Kind == PendingRemovalKind.Original)
            .Select(item => item.Key)
            .ToHashSetAsync(cancellationToken).ConfigureAwait(false);
        var pendingJobFolders = await db.PendingRemovals.AsNoTracking()
            .Where(item => item.Kind == PendingRemovalKind.JobFolder)
            .Select(item => item.Key)
            .ToHashSetAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new(assets, jobs, pendingRemovals, pendingJobFolders);
    }

    async Task<FindingKind?> VerifyBlobAsync(
        DocumentAssetKind kind, string digest, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = blobs.OpenUnverified(kind, digest);
            var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
            return string.Equals(actual, digest, StringComparison.Ordinal) ? null : FindingKind.DigestMismatch;
        }
        catch (FileNotFoundException)
        {
            return kind == DocumentAssetKind.Original ? FindingKind.MissingOriginal : FindingKind.MissingDerivative;
        }
        catch (DirectoryNotFoundException)
        {
            return kind == DocumentAssetKind.Original ? FindingKind.MissingOriginal : FindingKind.MissingDerivative;
        }
    }

    static bool IsDigest(string value) =>
        value.Length == SHA256.HashSizeInBytes * 2 && value.All(char.IsAsciiHexDigitLower);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Archive integrity check completed: {CheckedBlobs} blobs, {CheckedJobs} jobs, {Findings} findings ({ElapsedMs} ms)")]
    partial void LogCompleted(int checkedBlobs, int checkedJobs, int findings, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Error, Message = "Archive integrity check failed ({ErrorType})")]
    partial void LogFailed(string errorType);
}
