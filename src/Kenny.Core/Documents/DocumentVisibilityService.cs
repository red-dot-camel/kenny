using System.Data;
using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Jobs;
using Kenny.Core.Research;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Kenny.Core.Documents;

/// <summary>Changes one document or an exact owned Research selection, atomically and with audit history.</summary>
public sealed class DocumentVisibilityService(IDbContextFactory<KennyDb> databases, TimeProvider time, JobEvents jobEvents)
{
    public DocumentVisibilityService(IDbContextFactory<KennyDb> databases, TimeProvider time)
        : this(databases, time, new JobEvents()) { }

    const int MaximumSelection = 5_000;

    /// <summary>Changes an owned, accessible document at the revision shown by the caller.</summary>
    public async Task<DocumentVisibilityResult> SetAsync(
        Guid id, int revision, bool householdVisible, SignedInUser? caller, CancellationToken cancellationToken)
    {
        if (caller is null || id == Guid.Empty || revision < 1)
            return new(DocumentVisibilityStatus.NotFound);

        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        if (!await CurrentAccountAsync(db, caller, cancellationToken))
            return new(DocumentVisibilityStatus.NotFound);
        var document = await WithMetadata(db.Documents.FromSql(
            $"SELECT * FROM documents WHERE id = {id} AND trashed_at IS NULL FOR UPDATE"))
            .SingleOrDefaultAsync(cancellationToken);
        if (document is null)
            return new(DocumentVisibilityStatus.NotFound);
        if (document.OwnerId != caller.Id)
            return new(DocumentVisibilityStatus.NotOwned);
        if (document.Revision != revision)
            return new(DocumentVisibilityStatus.SelectionChanged);
        if (document.HouseholdVisible == householdVisible)
            return new(DocumentVisibilityStatus.Unchanged);

        Change(document, householdVisible, caller);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            jobEvents.RaiseAll();
            return new(DocumentVisibilityStatus.Succeeded, 1);
        }
        catch (PostgresException exception) when (exception.SqlState is
            PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
        {
            return new(DocumentVisibilityStatus.SelectionChanged);
        }
    }

    /// <summary>Changes exactly the persisted Research selection when every document is owned by the caller.</summary>
    public async Task<DocumentVisibilityResult> ChangeSelectionAsync(
        IReadOnlyList<DocumentMutationSelection> expected, bool householdVisible,
        SignedInUser? caller, CancellationToken cancellationToken)
    {
        if (!TryNormalize(expected, out var selection))
            return new(DocumentVisibilityStatus.SelectionChanged);
        if (caller is null)
            return new(DocumentVisibilityStatus.NotFound);

        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        if (!await CurrentAccountAsync(db, caller, cancellationToken))
            return new(DocumentVisibilityStatus.NotFound);
        var workspace = await db.ResearchWorkspaces.FromSql(
            $"SELECT * FROM research_workspaces WHERE account_id = {caller.Id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (workspace is null || !SameSelection(ResearchWorkspaceService.ReadState(workspace.StateJson).SelectedIds, selection))
            return new(DocumentVisibilityStatus.SelectionChanged);
        var ids = selection.Select(item => item.DocumentId).ToArray();
        var documents = await WithMetadata(db.Documents.FromSql(
            $"SELECT * FROM documents WHERE id = ANY ({ids}) ORDER BY id FOR UPDATE")).ToListAsync(cancellationToken);
        if (documents.Count != selection.Count)
            return new(DocumentVisibilityStatus.SelectionChanged);
        if (documents.Any(document => document.OwnerId != caller.Id))
            return new(DocumentVisibilityStatus.NotOwned);
        if (documents.Any(document => document.TrashedAt is not null))
            return new(DocumentVisibilityStatus.SelectionChanged);
        var revisions = selection.ToDictionary(item => item.DocumentId, item => item.Revision);
        if (documents.Any(document => document.Revision != revisions[document.Id]))
            return new(DocumentVisibilityStatus.SelectionChanged);

        var changed = 0;
        foreach (var document in documents.Where(item => item.HouseholdVisible != householdVisible))
        {
            Change(document, householdVisible, caller);
            changed++;
        }
        if (changed == 0)
            return new(DocumentVisibilityStatus.Unchanged);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            jobEvents.RaiseAll();
            return new(DocumentVisibilityStatus.Succeeded, changed);
        }
        catch (PostgresException exception) when (exception.SqlState is
            PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
        {
            return new(DocumentVisibilityStatus.SelectionChanged);
        }
    }

    void Change(Document document, bool householdVisible, SignedInUser caller)
    {
        var before = DocumentEditor.Snapshot(document);
        document.HouseholdVisible = householdVisible;
        document.Revision++;
        var correction = new DocumentCorrection
        {
            Revision = document.Revision,
            ReviewedById = caller.Id,
            ReviewedBy = caller.DisplayName,
            ReviewedAt = time.GetUtcNow(),
            BeforeJson = before.ToJson(),
            AfterJson = DocumentEditor.Snapshot(document).ToJson(),
        };
        document.Corrections.Add(correction);
    }

    static IQueryable<Document> WithMetadata(IQueryable<Document> documents) =>
        documents.Include(document => document.Correspondent)
            .Include(document => document.Type)
            .Include(document => document.Tags)
            .Include(document => document.Fields).ThenInclude(field => field.Field);

    static Task<bool> CurrentAccountAsync(KennyDb db, SignedInUser caller, CancellationToken cancellationToken) =>
        db.Accounts.FromSql(
            $"SELECT * FROM accounts WHERE id = {caller.Id} AND NOT disabled AND security_stamp = {caller.SecurityStamp} FOR UPDATE")
            .AnyAsync(cancellationToken);

    static bool TryNormalize(
        IReadOnlyList<DocumentMutationSelection> expected, out IReadOnlyList<DocumentMutationSelection> selection)
    {
        var valid = expected.Where(item => item.DocumentId != Guid.Empty && item.Revision > 0).ToArray();
        selection = valid.GroupBy(item => item.DocumentId).Select(group => group.First())
            .OrderBy(item => item.DocumentId).ToArray();
        return expected.Count > 0 && expected.Count <= MaximumSelection
            && selection.Count == expected.Count && valid.Length == expected.Count;
    }

    static bool SameSelection(
        IReadOnlyList<Guid> persisted, IReadOnlyList<DocumentMutationSelection> expected) =>
        persisted.Distinct().Order().SequenceEqual(expected.Select(item => item.DocumentId));
}
