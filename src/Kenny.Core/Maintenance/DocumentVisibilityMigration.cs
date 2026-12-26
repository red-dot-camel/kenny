using System.Data;
using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Kenny.Core.Maintenance;

/// <summary>Makes all current archive documents household-visible as an explicitly confirmed admin migration.</summary>
public sealed partial class DocumentVisibilityMigration(
    IDbContextFactory<KennyDb> databases,
    OperationGate operationGate,
    TimeProvider time,
    ILogger<DocumentVisibilityMigration>? logger = null)
{
    internal const string Confirmation = "HOUSEHOLD VISIBLE";

    /// <summary>Changes all current documents, including trashed documents, in one gated transaction.</summary>
    public async Task<DocumentVisibilityMigrationResult> RunAsync(
        SignedInUser? caller, string confirmation, CancellationToken cancellationToken)
    {
        if (caller is null || confirmation != Confirmation)
            return DocumentVisibilityMigrationResult.Refused();
        using var operation = await operationGate.BeginMaintenanceAsync(
            TimeSpan.FromSeconds(10), time, cancellationToken).ConfigureAwait(false);
        if (operation is null)
            return DocumentVisibilityMigrationResult.Busy();

        try
        {
            await using var db = await databases.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var admin = await db.Accounts.FromSql(
                $"SELECT * FROM accounts WHERE id = {caller.Id} AND NOT disabled AND is_admin AND security_stamp = {caller.SecurityStamp} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (admin is null)
                return DocumentVisibilityMigrationResult.Refused();
            var documents = await db.Documents.FromSql($"SELECT * FROM documents ORDER BY id FOR UPDATE")
                .Include(document => document.Correspondent)
                .Include(document => document.Type)
                .Include(document => document.Tags)
                .Include(document => document.Fields).ThenInclude(field => field.Field)
                .ToListAsync(cancellationToken);
            var now = time.GetUtcNow();
            var changed = 0;
            foreach (var document in documents.Where(item => !item.HouseholdVisible))
            {
                var before = DocumentEditor.Snapshot(document);
                document.HouseholdVisible = true;
                document.Revision++;
                document.Corrections.Add(new DocumentCorrection
                {
                    Revision = document.Revision,
                    ReviewedById = caller.Id,
                    ReviewedBy = caller.DisplayName,
                    ReviewedAt = now,
                    BeforeJson = before.ToJson(),
                    AfterJson = DocumentEditor.Snapshot(document).ToJson(),
                });
                changed++;
            }
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(DocumentVisibilityMigrationStatus.Succeeded, documents.Count, changed);
        }
        catch (Exception exception) when (exception is DbUpdateException or NpgsqlException)
        {
            if (logger is not null)
                LogFailed(logger, exception.GetType().Name);
            return DocumentVisibilityMigrationResult.Failed();
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Document visibility migration failed ({ExceptionType})")]
    static partial void LogFailed(ILogger logger, string exceptionType);
}
