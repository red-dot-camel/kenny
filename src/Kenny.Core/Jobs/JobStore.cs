using Kenny.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Jobs;

/// <summary>Reads and changes job rows. Every change is saved before it is announced through <see cref="JobEvents"/>.</summary>
public sealed class JobStore(IDbContextFactory<KennyDb> databases, JobEvents events, TimeProvider time)
{
    public async Task<Job> AddAsync(Job job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        await using (var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            db.Jobs.Add(job);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        events.Raise(job.Id);
        return job.Copy();
    }

    public async Task<Job?> GetAsync(string jobId, CancellationToken cancellationToken)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Jobs that are neither done nor cancelled, newest first.</summary>
    public async Task<IReadOnlyList<Job>> ListOpenAsync(CancellationToken cancellationToken)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.Jobs.AsNoTracking()
            .Where(j => j.State != JobState.Done && j.State != JobState.Cancelled)
            .OrderByDescending(j => j.Created)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Changes a job and saves it. Returns the saved job, or null when it does not exist. The row stays locked from read to
    /// save, so concurrent changes to the same job (the scan loop, a cancel, processing) apply one after the other and none
    /// is lost; changes to different jobs do not wait for each other.
    /// </summary>
    public async Task<Job?> UpdateAsync(string jobId, Action<Job> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        Job job;
        await using (var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var found = await db.Jobs.FromSql($"SELECT * FROM jobs WHERE id = {jobId} FOR UPDATE")
                .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (found is null)
                return null;
            change(found);
            found.Updated = time.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            job = found.Copy();
        }
        events.Raise(jobId);
        return job;
    }

    /// <summary>Jobs matching <paramref name="filter"/>, for start-up recovery and retention.</summary>
    public async Task<IReadOnlyList<Job>> FindAsync(System.Linq.Expressions.Expression<Func<Job, bool>> filter, CancellationToken cancellationToken)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.Jobs.AsNoTracking().Where(filter).ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}
