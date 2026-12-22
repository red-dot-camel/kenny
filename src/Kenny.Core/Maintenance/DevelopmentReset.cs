using System.Text.Json;
using Kenny.Core.Access;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Jobs;
using Kenny.Core.Paperless;
using Kenny.Core.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Kenny.Core.Maintenance;

/// <summary>Schedules and completes a development-only document reset before the server starts.</summary>
public sealed partial class DevelopmentReset(
    IHostEnvironment environment,
    IHostApplicationLifetime lifetime,
    IDbContextFactory<KennyDb> databases,
    IOptions<KennyOptions> options,
    IOptions<DevPaperlessImportOptions> importOptions,
    DatabaseConnection connection,
    AccountService accounts,
    TimeProvider time,
    ILogger<DevelopmentReset> logger)
{
    const string Key = "development-document-reset";
    const string Confirmation = "DELETE DOCUMENTS";

    sealed record Request(string State, string? Jobs, string? Archive);

    /// <summary>Schedules a reset for the next start and stops this server.</summary>
    public async Task<bool> ScheduleAsync(SignedInUser? caller, string confirmation, CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment() || confirmation != Confirmation || caller is null)
            return false;

        try
        {
            if (await accounts.CurrentAsync(caller.Id, caller.SecurityStamp, cancellationToken).ConfigureAwait(false) is not { IsAdmin: true })
                return false;
            var (jobs, archive) = Paths();
            await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var row = await db.Settings.FindAsync([Key], cancellationToken).ConfigureAwait(false);
            if (row is null)
            {
                row = new SettingRow { Key = Key, Json = "", ChangedBy = caller.Username, Changed = time.GetUtcNow() };
                db.Settings.Add(row);
            }
            row.Json = JsonSerializer.Serialize(new Request("pending", jobs, archive));
            row.ChangedBy = caller.Username;
            row.Changed = time.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            lifetime.StopApplication();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException
            or DbUpdateException or NpgsqlException)
        {
            LogScheduleFailed(logger);
            return false;
        }
    }

    /// <summary>Completes a pending reset exclusively, or refuses to start if it cannot be completed safely.</summary>
    public async Task<bool> CompletePendingAsync(DatabaseLease lease, CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment())
            return false;
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var row = await db.Settings.FindAsync([Key], cancellationToken).ConfigureAwait(false);
        if (row is null)
            return false;
        var request = JsonSerializer.Deserialize<Request>(row.Json)
            ?? throw new InvalidDataException("Invalid development reset request.");
        if (request.State == "completed")
            return false;
        if (request.State != "pending")
            throw new InvalidDataException("Invalid development reset state.");
        if (!await lease.TryResetLockAsync(cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("Stop every other Kenny process before completing the development reset.");
        try
        {
            var (jobs, archive) = Paths();
            if (request.Jobs != jobs || request.Archive != archive)
                throw new InvalidOperationException("Storage paths changed after the development reset was requested.");
            var jobFolders = JobFoldersToDelete(jobs);
            var blobFiles = BlobFilesToDelete(archive);
            foreach (var folder in jobFolders)
                Directory.Delete(folder, recursive: true);
            foreach (var file in blobFiles)
                File.Delete(file);

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            // A tag with a definition is a setting the user wrote, not archive data: it survives the reset.
            await db.Database.ExecuteSqlRawAsync("""
                DELETE FROM maintenance_sessions;
                DELETE FROM research_workspaces;
                DELETE FROM paperless_import_jobs;
                DELETE FROM documents;
                DELETE FROM jobs;
                DELETE FROM correspondents;
                DELETE FROM document_types;
                DELETE FROM document_tags AS t
                WHERE t.rule = '' AND t.exclusion = '' AND t.mode = 'Prefill'
                    AND NOT EXISTS (SELECT 1 FROM document_tag_subjects AS s WHERE s.tag_id = t.id);
                DELETE FROM document_fields;
                """, cancellationToken).ConfigureAwait(false);
            row.Json = JsonSerializer.Serialize(new Request("completed", null, null));
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            await lease.ReleaseResetLockAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    (string Jobs, string Archive) Paths()
    {
        var settings = options.Value;
        var jobs = Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.Jobs.Folder));
        var archive = Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.Archive.Folder));
        var keys = Path.GetFullPath(settings.SignIn.KeyFolder);
        var context = Path.GetFullPath(settings.Context.File);
        var export = FullPath(importOptions.Value.PaperlessExportFolder);
        var protectedFiles = new[] { context, FullPath(settings.Mistral.KeyFile),
            FullPath(settings.Paperless.TokenFile), FullPath(connection.Options.PasswordFile) };
        if (UnsafeRoot(jobs) || UnsafeRoot(archive) || Overlaps(jobs, archive)
            || Overlaps(jobs, keys) || Overlaps(archive, keys)
            || Overlaps(jobs, export) || Overlaps(archive, export)
            || protectedFiles.Any(path => Contains(jobs, path) || Contains(archive, path)))
            throw new InvalidOperationException("Document storage paths are unsafe for a development reset.");
        CheckAncestors(jobs);
        CheckAncestors(archive);
        CheckAncestors(keys);
        CheckAncestors(export);
        foreach (var path in protectedFiles)
            CheckAncestors(path);
        return (jobs, archive);
    }

    string FullPath(string path) => Path.GetFullPath(HomePath.Expand(path), environment.ContentRootPath);

    static bool UnsafeRoot(string path) =>
        path == Path.GetPathRoot(path) || path == Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    static bool Contains(string root, string path) =>
        path == root || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    static bool Overlaps(string first, string second) => Contains(first, second) || Contains(second, first);

    static void CheckAncestors(string path)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if (new FileInfo(current).LinkTarget is not null
                || (Directory.Exists(current) || File.Exists(current))
                && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Document storage cannot contain symbolic links.");
        }
    }

    static List<string> JobFoldersToDelete(string root)
    {
        if (!Directory.Exists(root))
            return [];
        var folders = new List<string>();
        foreach (var entry in Directory.EnumerateFileSystemEntries(root))
        {
            if (!JobFolders.IsValidId(Path.GetFileName(entry)) || !Directory.Exists(entry))
                throw new IOException("Unexpected entry in the jobs folder.");
            CheckTree(entry);
            folders.Add(entry);
        }
        return folders;
    }

    static void CheckTree(string folder)
    {
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Job storage cannot contain symbolic links.");
        foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Job storage cannot contain symbolic links.");
            if ((attributes & FileAttributes.Directory) != 0)
                CheckTree(entry);
        }
    }

    static List<string> BlobFilesToDelete(string root)
    {
        if (!Directory.Exists(root))
            return [];
        var files = new List<string>();
        foreach (var entry in Directory.EnumerateFileSystemEntries(root))
        {
            var name = Path.GetFileName(entry);
            if (name is not ("originals" or "derivatives" or "thumbnails-v1") || !Directory.Exists(entry)
                || (File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Unexpected entry in the archive folder.");
            foreach (var file in Directory.EnumerateFileSystemEntries(entry))
            {
                var attributes = File.GetAttributes(file);
                var fileName = Path.GetFileName(file);
                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0
                    || !(fileName.Length == 64 && fileName.All(char.IsAsciiHexDigitLower)
                        || fileName.Length == 37 && fileName.StartsWith(".tmp-", StringComparison.Ordinal)
                            && fileName[5..].All(char.IsAsciiHexDigitLower)))
                    throw new IOException("Unexpected entry in the archive blob folder.");
                files.Add(file);
            }
        }
        return files;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The development document reset could not be scheduled")]
    static partial void LogScheduleFailed(ILogger logger);
}
