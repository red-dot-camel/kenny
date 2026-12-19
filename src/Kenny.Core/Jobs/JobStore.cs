using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Jobs;

/// <summary>Reads and changes job rows. Every change is saved before it is announced through <see cref="JobEvents"/>.</summary>
public sealed class JobStore(IDbContextFactory<KennyDb> databases, JobEvents events, TimeProvider time) : IDisposable
{
    // SQLite allows one writer; serialising here avoids "database is locked" under concurrent jobs.
    readonly SemaphoreSlim _write = new(1, 1);

    /// <summary>Creates the database. Returns true when an existing one had another schema version and was recreated empty.</summary>
    public async Task<bool> EnsureCreatedAsync(CancellationToken cancellationToken)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var recreate = false;
        if (await db.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false))
        {
            var tables = await ScalarAsync(db, "SELECT count(*) FROM sqlite_master WHERE type = 'table'", cancellationToken).ConfigureAwait(false);
            var version = await ScalarAsync(db, "PRAGMA user_version", cancellationToken).ConfigureAwait(false);
            recreate = tables > 0 && version != KennyDb.SchemaVersion;
        }
        if (recreate)
            await db.Database.EnsureDeletedAsync(cancellationToken).ConfigureAwait(false);
        if (await db.Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false))
        {
            // The version is a constant, not input; PRAGMA takes no parameters.
#pragma warning disable EF1002
            await db.Database.ExecuteSqlRawAsync($"PRAGMA user_version = {KennyDb.SchemaVersion}", cancellationToken).ConfigureAwait(false);
#pragma warning restore EF1002
        }
        return recreate;
    }

    static async Task<long> ScalarAsync(KennyDb db, string sql, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        var opened = connection.State != System.Data.ConnectionState.Open;
        if (opened)
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
        }
        finally
        {
            if (opened)
                await connection.CloseAsync().ConfigureAwait(false);
        }
    }

    public async Task<Job> AddAsync(Job job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        await _write.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            db.Jobs.Add(job);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _write.Release();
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

    /// <summary>Changes a job and saves it. Returns the saved job, or null when it does not exist.</summary>
    public async Task<Job?> UpdateAsync(string jobId, Action<Job> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        Job job;
        await _write.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var found = await db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken).ConfigureAwait(false);
            if (found is null)
                return null;
            change(found);
            found.Updated = time.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            job = found.Copy();
        }
        finally
        {
            _write.Release();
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

    public void Dispose() => _write.Dispose();
}
