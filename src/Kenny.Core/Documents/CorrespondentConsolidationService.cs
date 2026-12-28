using System.Data;
using Kenny.Core.Access;
using Kenny.Core.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Kenny.Core.Documents;

/// <summary>Applies auditable correspondent merges, renames, exclusions and conflict-checked undo.</summary>
public sealed class CorrespondentConsolidationService(
    IDbContextFactory<KennyDb> databases,
    TimeProvider time)
{
    const int MaximumMergeMembers = 100;

    public async Task<IReadOnlyList<CorrespondentConsolidationHistory>> HistoryAsync(
        SignedInUser? caller, CancellationToken cancellationToken)
    {
        if (caller is null)
            return [];
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        if (!await IsAdminAsync(db, caller, cancellationToken).ConfigureAwait(false))
            return [];
        return await db.CorrespondentConsolidations.AsNoTracking().OrderByDescending(c => c.Created).Take(20)
            .Select(c => new CorrespondentConsolidationHistory(
                c.Id, c.CanonicalId, c.CanonicalNameAfter, c.Members.Count, c.Documents.Count, c.Created, c.Undone))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<CorrespondentCommandResult> MergeAsync(
        int canonicalId,
        IReadOnlyCollection<int> selectedIds,
        string canonicalName,
        SignedInUser? caller,
        CancellationToken cancellationToken)
    {
        if (caller is null || selectedIds.Count is < 1 or > MaximumMergeMembers
            || canonicalId <= 0 || !selectedIds.Contains(canonicalId))
            return new(CorrespondentCommandStatus.Invalid);
        var name = CorrespondentNames.Clean(canonicalName);
        var normalized = CorrespondentNames.Normalize(name);
        if (name.Length == 0 || name.Length > 128 || normalized.Length == 0)
            return new(CorrespondentCommandStatus.Invalid);

        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            .ConfigureAwait(false);
        if (!await IsAdminAsync(db, caller, cancellationToken).ConfigureAwait(false))
            return new(CorrespondentCommandStatus.Forbidden);
        await LockAsync(db, cancellationToken).ConfigureAwait(false);

        var ids = selectedIds.Append(canonicalId).Distinct().Order().ToArray();
        var identities = await db.Set<Correspondent>().Where(c => ids.Contains(c.Id)).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (identities.Count != ids.Length || identities.Any(c => c.MergedIntoId is not null))
            return new(CorrespondentCommandStatus.NotFound);
        var canonical = identities.Single(c => c.Id == canonicalId);
        var others = identities.Where(c => c.Id != canonicalId).OrderBy(c => c.Id).ToArray();
        if (others.Length == 0)
            return new(CorrespondentCommandStatus.Invalid);

        var taken = await NameOwnersAsync(db, normalized, ids, cancellationToken).ConfigureAwait(false);
        if (taken.Count > 0)
            return new(CorrespondentCommandStatus.Conflict, NameTakenBy: taken);

        var now = time.GetUtcNow();
        var consolidation = new CorrespondentConsolidation
        {
            CanonicalId = canonicalId,
            CanonicalNameBefore = canonical.Name,
            CanonicalNormalizedNameBefore = canonical.NormalizedName,
            CanonicalNameAfter = name,
            CreatedById = caller.Id,
            Created = now,
        };
        foreach (var member in others)
        {
            consolidation.Members.Add(new()
            {
                ConsolidationId = consolidation.Id,
                CorrespondentId = member.Id,
                NameBefore = member.Name,
                NormalizedNameBefore = member.NormalizedName,
                RevisionBefore = member.Revision,
            });
            await AddAliasAsync(db, member, member.Name, now, consolidation.Id, cancellationToken).ConfigureAwait(false);
            member.MergedIntoId = canonicalId;
            member.Revision++;
        }
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (canonical.Name != name)
        {
            await AddAliasAsync(db, canonical, canonical.Name, now, consolidation.Id, cancellationToken).ConfigureAwait(false);
            canonical.Name = name;
            canonical.NormalizedName = normalized;
        }
        canonical.Revision++;
        consolidation.CanonicalRevisionAfter = canonical.Revision;

        var memberIds = others.Select(c => c.Id).ToArray();
        var documents = await db.Documents.Where(d => d.CorrespondentId != null && memberIds.Contains(d.CorrespondentId.Value))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var document in documents)
        {
            consolidation.Documents.Add(new()
            {
                ConsolidationId = consolidation.Id,
                DocumentId = document.Id,
                CorrespondentIdBefore = document.CorrespondentId!.Value,
                RevisionAfter = document.Revision + 1,
            });
            document.CorrespondentId = canonicalId;
            document.Revision++;
        }
        db.CorrespondentConsolidations.Add(consolidation);
        var pending = await db.CorrespondentPendingMatches
            .Where(p => p.State == CorrespondentPendingMatchState.Pending
                && ids.Contains(p.CorrespondentId)
                && p.CandidateIds.Any(id => ids.Contains(id)))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var match in pending)
        {
            match.State = CorrespondentPendingMatchState.Confirmed;
            match.Resolved = now;
        }
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new(CorrespondentCommandStatus.Saved, consolidation.Id);
        }
        catch (Exception exception) when (IsConcurrency(exception))
        {
            return new(CorrespondentCommandStatus.Conflict);
        }
    }

    public async Task<CorrespondentCommandResult> RenameAsync(
        int correspondentId, string canonicalName, SignedInUser? caller, CancellationToken cancellationToken)
    {
        var name = CorrespondentNames.Clean(canonicalName);
        var normalized = CorrespondentNames.Normalize(name);
        if (caller is null || correspondentId <= 0 || name.Length == 0 || name.Length > 128 || normalized.Length == 0)
            return new(CorrespondentCommandStatus.Invalid);
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            .ConfigureAwait(false);
        if (!await IsAdminAsync(db, caller, cancellationToken).ConfigureAwait(false))
            return new(CorrespondentCommandStatus.Forbidden);
        await LockAsync(db, cancellationToken).ConfigureAwait(false);
        var correspondent = await db.Set<Correspondent>().SingleOrDefaultAsync(
            c => c.Id == correspondentId && c.MergedIntoId == null, cancellationToken).ConfigureAwait(false);
        if (correspondent is null)
            return new(CorrespondentCommandStatus.NotFound);
        if (correspondent.Name == name)
            return new(CorrespondentCommandStatus.Saved);
        var taken = await NameOwnersAsync(db, normalized, [correspondentId], cancellationToken).ConfigureAwait(false);
        if (taken.Count > 0)
            return new(CorrespondentCommandStatus.Conflict, NameTakenBy: taken);
        await AddAliasAsync(db, correspondent, correspondent.Name, time.GetUtcNow(), null, cancellationToken)
            .ConfigureAwait(false);
        correspondent.Name = name;
        correspondent.NormalizedName = normalized;
        correspondent.Revision++;
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new(CorrespondentCommandStatus.Saved);
        }
        catch (Exception exception) when (IsConcurrency(exception))
        {
            return new(CorrespondentCommandStatus.Conflict);
        }
    }

    public async Task<CorrespondentCommandResult> ExcludeAsync(
        int leftId, int rightId, SignedInUser? caller, CancellationToken cancellationToken)
    {
        if (leftId <= 0 || rightId <= 0 || leftId == rightId)
            return new(CorrespondentCommandStatus.Invalid);
        var left = Math.Min(leftId, rightId);
        var right = Math.Max(leftId, rightId);
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        if (!await IsAdminAsync(db, caller, cancellationToken).ConfigureAwait(false))
            return new(CorrespondentCommandStatus.Forbidden);
        if (await db.Set<Correspondent>().Where(c => c.Id == left || c.Id == right).CountAsync(cancellationToken) != 2)
            return new(CorrespondentCommandStatus.NotFound);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO correspondent_match_exclusions (left_correspondent_id, right_correspondent_id, created)
            VALUES ({left}, {right}, {time.GetUtcNow()})
            ON CONFLICT (left_correspondent_id, right_correspondent_id) DO NOTHING
            """, cancellationToken).ConfigureAwait(false);
        await db.CorrespondentPendingMatches
            .Where(p => p.State == CorrespondentPendingMatchState.Pending
                && ((p.CorrespondentId == left && p.CandidateIds.Contains(right))
                    || (p.CorrespondentId == right && p.CandidateIds.Contains(left))))
            .ExecuteUpdateAsync(update => update
                .SetProperty(p => p.State, CorrespondentPendingMatchState.KeptSeparate)
                .SetProperty(p => p.Resolved, time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
        return new(CorrespondentCommandStatus.Saved);
    }

    public async Task<CorrespondentCommandResult> ResetExclusionAsync(
        int leftId, int rightId, SignedInUser? caller, CancellationToken cancellationToken)
    {
        var left = Math.Min(leftId, rightId);
        var right = Math.Max(leftId, rightId);
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        if (!await IsAdminAsync(db, caller, cancellationToken).ConfigureAwait(false))
            return new(CorrespondentCommandStatus.Forbidden);
        var count = await db.Set<CorrespondentMatchExclusion>()
            .Where(e => e.LeftCorrespondentId == left && e.RightCorrespondentId == right)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        if (count > 0)
            await db.CorrespondentPendingMatches
                .Where(p => p.State == CorrespondentPendingMatchState.KeptSeparate
                    && ((p.CorrespondentId == left && p.CandidateIds.Contains(right))
                        || (p.CorrespondentId == right && p.CandidateIds.Contains(left))))
                .ExecuteUpdateAsync(update => update
                    .SetProperty(p => p.State, CorrespondentPendingMatchState.Pending)
                    .SetProperty(p => p.Resolved, (DateTimeOffset?)null), cancellationToken).ConfigureAwait(false);
        return new(count == 0 ? CorrespondentCommandStatus.NotFound : CorrespondentCommandStatus.Saved);
    }

    public async Task<CorrespondentCommandResult> UndoAsync(
        Guid consolidationId, SignedInUser? caller, CancellationToken cancellationToken)
    {
        if (caller is null || consolidationId == Guid.Empty)
            return new(CorrespondentCommandStatus.Invalid);
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            .ConfigureAwait(false);
        if (!await IsAdminAsync(db, caller, cancellationToken).ConfigureAwait(false))
            return new(CorrespondentCommandStatus.Forbidden);
        await LockAsync(db, cancellationToken).ConfigureAwait(false);
        var consolidation = await db.CorrespondentConsolidations
            .Include(c => c.Members).Include(c => c.Documents)
            .SingleOrDefaultAsync(c => c.Id == consolidationId, cancellationToken).ConfigureAwait(false);
        if (consolidation is null)
            return new(CorrespondentCommandStatus.NotFound);
        if (consolidation.Undone is not null)
            return new(CorrespondentCommandStatus.Invalid);

        var canonical = await db.Set<Correspondent>().SingleOrDefaultAsync(
            c => c.Id == consolidation.CanonicalId, cancellationToken).ConfigureAwait(false);
        var memberIds = consolidation.Members.Select(m => m.CorrespondentId).ToArray();
        var members = await db.Set<Correspondent>().Where(c => memberIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, cancellationToken).ConfigureAwait(false);
        var documentIds = consolidation.Documents.Select(d => d.DocumentId).ToArray();
        var documents = await db.Documents.Where(d => documentIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, cancellationToken)
            .ConfigureAwait(false);
        if (canonical is null)
            return new(CorrespondentCommandStatus.Conflict, consolidationId);
        var safe = canonical.Revision == consolidation.CanonicalRevisionAfter
            && canonical.Name == consolidation.CanonicalNameAfter
            && members.Count == memberIds.Length
            && documents.Count == documentIds.Length
            && consolidation.Members.All(member =>
                members.TryGetValue(member.CorrespondentId, out var current)
                && current.Revision == member.RevisionBefore + 1
                && current.MergedIntoId == consolidation.CanonicalId)
            && consolidation.Documents.All(change =>
                documents.TryGetValue(change.DocumentId, out var document)
                && document.Revision == change.RevisionAfter
                && document.CorrespondentId == consolidation.CanonicalId);
        if (!safe)
            return new(CorrespondentCommandStatus.Conflict, consolidationId);

        var aliases = await db.Set<CorrespondentAlias>()
            .Where(a => a.ConsolidationId == consolidation.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        db.RemoveRange(aliases);
        canonical.Name = consolidation.CanonicalNameBefore;
        canonical.NormalizedName = consolidation.CanonicalNormalizedNameBefore;
        canonical.Revision++;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        foreach (var change in consolidation.Documents)
        {
            var document = documents[change.DocumentId];
            document.CorrespondentId = change.CorrespondentIdBefore;
            document.Revision++;
        }
        foreach (var before in consolidation.Members)
        {
            var member = members[before.CorrespondentId];
            member.Name = before.NameBefore;
            member.NormalizedName = before.NormalizedNameBefore;
            member.MergedIntoId = null;
            member.Revision++;
        }
        var affectedIds = memberIds.Append(consolidation.CanonicalId).ToArray();
        var confirmed = await db.CorrespondentPendingMatches
            .Where(p => p.State == CorrespondentPendingMatchState.Confirmed
                && affectedIds.Contains(p.CorrespondentId)
                && p.CandidateIds.Any(id => affectedIds.Contains(id)))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var pending in confirmed)
        {
            pending.State = CorrespondentPendingMatchState.Pending;
            pending.Resolved = null;
        }
        consolidation.Undone = time.GetUtcNow();
        consolidation.UndoneById = caller.Id;
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new(CorrespondentCommandStatus.Saved, consolidationId);
        }
        catch (Exception exception) when (IsConcurrency(exception))
        {
            return new(CorrespondentCommandStatus.Conflict, consolidationId);
        }
    }

    static Task<int> LockAsync(KennyDb db, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(279, 1)", cancellationToken);

    static Task<bool> IsAdminAsync(KennyDb db, SignedInUser? caller, CancellationToken cancellationToken) =>
        caller is null
            ? Task.FromResult(false)
            : db.Accounts.AnyAsync(a => a.Id == caller.Id && !a.Disabled && a.IsAdmin
                && a.SecurityStamp == caller.SecurityStamp, cancellationToken);

    /// <summary>The active identities outside <paramref name="allowedIds"/> that already hold this normalized name, directly or as an alias.</summary>
    static async Task<IReadOnlyList<int>> NameOwnersAsync(
        KennyDb db, string normalized, int[] allowedIds, CancellationToken cancellationToken)
    {
        var direct = await db.Set<Correspondent>().AsNoTracking().Where(c => c.MergedIntoId == null
                && c.NormalizedName == normalized && !allowedIds.Contains(c.Id)).Select(c => c.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var aliased = await AliasOwnersOutsideAsync(db, normalized, allowedIds, cancellationToken).ConfigureAwait(false);
        return [.. direct.Concat(aliased).Distinct().Order()];
    }

    /// <summary>Whether an alias with this normalized name belongs to an active identity outside <paramref name="allowedIds"/>.</summary>
    internal static async Task<bool> AliasOwnedByOtherAsync(
        KennyDb db, string normalized, int[] allowedIds, CancellationToken cancellationToken) =>
        (await AliasOwnersOutsideAsync(db, normalized, allowedIds, cancellationToken).ConfigureAwait(false)).Count > 0;

    static async Task<List<int>> AliasOwnersOutsideAsync(
        KennyDb db, string normalized, int[] allowedIds, CancellationToken cancellationToken)
    {
        var holders = await db.Set<CorrespondentAlias>().AsNoTracking()
            .Where(a => a.NormalizedName == normalized).Select(a => a.CorrespondentId).Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (holders.Count == 0)
            return [];
        var chains = await CorrespondentChains.LoadAsync(db, cancellationToken).ConfigureAwait(false);
        return [.. holders.Select(chains.Active).Distinct().Where(owner => !allowedIds.Contains(owner))];
    }

    static async Task AddAliasAsync(
        KennyDb db, Correspondent correspondent, string name, DateTimeOffset created, Guid? consolidationId,
        CancellationToken cancellationToken)
    {
        var exact = db.Set<CorrespondentAlias>().Local.FirstOrDefault(alias =>
            alias.CorrespondentId == correspondent.Id && alias.Name == name);
        if (exact is not null
            || correspondent.Aliases.Any(alias => alias.Name == name)
            || await db.Set<CorrespondentAlias>().AnyAsync(alias =>
                alias.CorrespondentId == correspondent.Id && alias.Name == name, cancellationToken).ConfigureAwait(false))
            return;
        db.Add(new CorrespondentAlias
        {
            CorrespondentId = correspondent.Id,
            Name = name,
            NormalizedName = CorrespondentNames.Normalize(name),
            Created = created,
            ConsolidationId = consolidationId,
        });
    }

    static bool IsConcurrency(Exception exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected }
        || exception is DbUpdateConcurrencyException;
}
