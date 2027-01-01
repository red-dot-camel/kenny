using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Jobs;

/// <summary>Applies archive visibility to jobs and their retained files.</summary>
public sealed class JobAccess(IDbContextFactory<KennyDb> databases)
{
    /// <summary>Returns a shared unfiled job or a job whose associated documents are all visible.</summary>
    public async Task<Job?> GetAsync(string id, SignedInUser? caller, CancellationToken cancellationToken)
    {
        if (caller is null)
            return null;
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await VisibleTo(db, caller).AsNoTracking().SingleOrDefaultAsync(j => j.Id == id, cancellationToken)
            .ConfigureAwait(false);
    }

    internal async Task<T?> WithLockedAccessAsync<T>(
        string id, SignedInUser? caller, Func<Task<T>> action, CancellationToken cancellationToken) where T : class
        => await WithLockedAccessAsync(id, caller, (_, _) => action(), sharedJobLock: false, cancellationToken).ConfigureAwait(false);

    internal Task<T?> WithLockedAccessAsync<T>(
        string id, SignedInUser? caller, Func<KennyDb, Job, Task<T>> action, CancellationToken cancellationToken) where T : class =>
        WithLockedAccessAsync(id, caller, action, sharedJobLock: false, cancellationToken);

    /// <summary>Reads a job while its access and associations cannot change. Concurrent readers may proceed together.</summary>
    public async Task<bool> ReadWhileVisibleAsync(
        string id, SignedInUser? caller, Func<Task> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        return await WithLockedAccessAsync(id, caller, async (_, _) =>
        {
            await read().ConfigureAwait(false);
            return ReadCompleted.Instance;
        }, sharedJobLock: true, cancellationToken).ConfigureAwait(false) is not null;
    }

    async Task<T?> WithLockedAccessAsync<T>(
        string id, SignedInUser? caller, Func<KennyDb, Job, Task<T>> action, bool sharedJobLock, CancellationToken cancellationToken) where T : class
    {
        if (caller is null)
            return null;
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var account = await db.Accounts.FromSql(
            $"SELECT * FROM accounts WHERE id = {caller.Id} FOR SHARE").AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (account is null || account.Disabled || account.SecurityStamp != caller.SecurityStamp)
            return null;
        // Filing takes this lock before adding a link or a scan-source document.
        var jobs = sharedJobLock
            ? db.Jobs.FromSql($"SELECT * FROM jobs WHERE id = {id} FOR SHARE")
            : db.Jobs.FromSql($"SELECT * FROM jobs WHERE id = {id} FOR NO KEY UPDATE");
        var job = await jobs.AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (job is null)
            return null;
        await db.Documents.FromSql($"""
            SELECT d.* FROM documents AS d
            WHERE d.id = {job.DocumentId}
               OR (d.source = 'scan' AND d.source_item_id = {id})
               OR EXISTS (SELECT 1 FROM document_jobs AS j WHERE j.document_id = d.id AND j.job_id = {id})
            ORDER BY d.id FOR SHARE
            """).AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        if (!await VisibleTo(db, caller).AnyAsync(j => j.Id == id, cancellationToken).ConfigureAwait(false))
            return null;
        var result = await action(db, job).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    sealed class ReadCompleted
    {
        public static readonly ReadCompleted Instance = new();
    }

    /// <summary>Removes inaccessible jobs from every inbox group without disclosing their identifiers.</summary>
    public async Task<JobInboxSnapshot> FilterAsync(JobInboxSnapshot snapshot, SignedInUser? caller, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (caller is null)
            return new([], [], [], []);
        var ids = snapshot.Ready.Concat(snapshot.Working).Concat(snapshot.Recovery).Concat(snapshot.History)
            .Select(j => j.Id).Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0)
            return snapshot;
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var visible = await VisibleTo(db, caller).Where(j => ids.Contains(j.Id))
            .Select(j => j.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var allowed = visible.ToHashSet(StringComparer.Ordinal);
        return new(
            snapshot.Ready.Where(j => allowed.Contains(j.Id)).ToList(),
            snapshot.Working.Where(j => allowed.Contains(j.Id)).ToList(),
            snapshot.Recovery.Where(j => allowed.Contains(j.Id)).ToList(),
            snapshot.History.Where(j => allowed.Contains(j.Id)).ToList());
    }

    static IQueryable<Job> VisibleTo(KennyDb db, SignedInUser caller)
    {
        var visible = DocumentReader.VisibleTo(db, caller);
        var links = db.Set<DocumentJob>();
        return db.Jobs.Where(job =>
            db.Accounts.Any(a => a.Id == caller.Id && !a.Disabled && a.SecurityStamp == caller.SecurityStamp)
            && !job.HasDeletedDocument
            && !db.DeletedDocumentSources.Any(t => t.Source == "scan" && t.SourceItemId == job.Id && t.SourcePart == 1)
            && (job.DocumentId == null || visible.Any(document => document.Id == job.DocumentId))
            && !links.Any(link => link.JobId == job.Id && !visible.Any(document => document.Id == link.DocumentId))
            && !db.Documents.Any(document => document.Source == "scan" && document.SourceItemId == job.Id
                && !visible.Any(allowed => allowed.Id == document.Id))
            && (job.State != JobState.Done || job.DocumentId != null
                || links.Any(link => link.JobId == job.Id)
                || db.Documents.Any(document => document.Source == "scan" && document.SourceItemId == job.Id)));
    }
}
