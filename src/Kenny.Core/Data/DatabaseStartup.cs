using Kenny.Core.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Kenny.Core.Data;

/// <summary>
/// Gets the database ready before anything reads it: checks the settings, waits briefly for PostgreSQL and applies the
/// migrations. The host runs it after building and before starting, because building the options reads the settings
/// from the database. One process, so no lock is needed around the migrations.
/// </summary>
public sealed partial class DatabaseStartup(
    DatabaseConnection connection,
    IDbContextFactory<KennyDb> databases,
    DatabaseTimings timings,
    TimeProvider time,
    ILogger<DatabaseStartup> logger)
{
    // The server is still starting or recovering; worth waiting for.
    const string CannotConnectNow = "57P03";

    public Task<DatabaseStartResult> RunAsync(CancellationToken cancellationToken) => RunAsync(null, cancellationToken);

    /// <summary>Prepares the database, acquiring the host's lease after connection and before migrations.</summary>
    public async Task<DatabaseStartResult> RunAsync(Func<CancellationToken, Task>? beforeMigrations, CancellationToken cancellationToken)
    {
        var options = connection.Options;
        var errors = KennyOptionsValidator.CheckDatabase(options);
        if (errors.Count > 0)
        {
            foreach (var error in errors)
                LogInvalidSetting(error);
            return DatabaseStartResult.InvalidSettings;
        }
        if (!connection.HasPassword)
        {
            LogNoPassword(options.PasswordFile);
            return DatabaseStartResult.NoPassword;
        }

        var connected = await WaitForConnectionAsync(options, cancellationToken).ConfigureAwait(false);
        if (connected != DatabaseStartResult.Ready)
            return connected;

        if (beforeMigrations is not null)
            await beforeMigrations(cancellationToken).ConfigureAwait(false);

        try
        {
            await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            // EF reads the history table before creating it and logs the failed read as an error, which would alarm
            // whoever reads the log of a first start. Created here first, the read finds it.
            await db.GetService<IHistoryRepository>().CreateIfNotExistsAsync(cancellationToken).ConfigureAwait(false);
            await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            var latest = db.Database.GetMigrations().LastOrDefault() ?? "none";
            LogReady(options.Host, options.Port, options.Name, latest);
            return DatabaseStartResult.Ready;
        }
        catch (Exception e) when (e is NpgsqlException || e.InnerException is NpgsqlException)
        {
            // EF wraps errors it considers transient in an InvalidOperationException.
            LogMigrationFailed(e);
            return DatabaseStartResult.MigrationFailed;
        }
    }

    async Task<DatabaseStartResult> WaitForConnectionAsync(DatabaseOptions options, CancellationToken cancellationToken)
    {
        var deadline = time.GetUtcNow() + timings.StartupWait;
        while (true)
        {
            try
            {
                // Npgsql directly: EF's execution strategy would wrap the errors this loop tells apart.
                await using var probe = new NpgsqlConnection(connection.ConnectionString);
                await probe.OpenAsync(cancellationToken).ConfigureAwait(false);
                return DatabaseStartResult.Ready;
            }
            catch (PostgresException e) when (e.SqlState != CannotConnectNow)
            {
                // The server answered: waiting will not help. Its message names the user or database, never the password.
                LogRefused(options.Host, options.Port, options.Name, options.User, e.SqlState, e.MessageText);
                return DatabaseStartResult.Refused;
            }
            catch (NpgsqlException e)
            {
                if (time.GetUtcNow() >= deadline)
                {
                    LogUnreachable(options.Host, options.Port, timings.StartupWait.TotalSeconds, e.Message);
                    return DatabaseStartResult.Unreachable;
                }
                LogWaiting(options.Host, options.Port);
                await Task.Delay(timings.RetryDelay, time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Critical, Message = "Invalid database setting: {Error}")]
    partial void LogInvalidSetting(string error);

    [LoggerMessage(Level = LogLevel.Critical, Message = "The database password file {File} (Kenny:Database:PasswordFile) is missing or empty")]
    partial void LogNoPassword(string file);

    [LoggerMessage(Level = LogLevel.Information, Message = "Waiting for the database at {Host}:{Port}")]
    partial void LogWaiting(string host, int port);

    [LoggerMessage(Level = LogLevel.Critical, Message = "The database at {Host}:{Port} did not answer within {Seconds} s: {Reason}")]
    partial void LogUnreachable(string host, int port, double seconds, string reason);

    [LoggerMessage(Level = LogLevel.Critical, Message = "The database at {Host}:{Port} refused database {Name} for user {User}: {SqlState} {Reason}")]
    partial void LogRefused(string host, int port, string name, string user, string sqlState, string reason);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Applying the database migrations failed")]
    partial void LogMigrationFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database {Host}:{Port}/{Name} ready at migration {Migration}")]
    partial void LogReady(string host, int port, string name, string migration);
}
