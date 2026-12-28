using System.Data;
using Kenny.Core.Data;
using Kenny.Core.Rules;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Kenny.Core.Documents;

/// <summary>Resolves correspondent names locally before any path creates archive vocabulary.</summary>
public sealed class CorrespondentResolutionService(IDbContextFactory<KennyDb> databases, TimeProvider time)
{
    public CorrespondentResolutionService(IDbContextFactory<KennyDb> databases)
        : this(databases, TimeProvider.System) { }

    const int MaximumCandidates = 6;
    const double CandidateThreshold = 0.35;

    public async Task<CorrespondentResolution> ResolveAsync(
        string input, CancellationToken cancellationToken, bool create = false, bool keepSeparate = false,
        Core.Access.SignedInUser? caller = null)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            var result = await ResolveAsync(db, input, cancellationToken, create, keepSeparate, caller)
                .ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw new CorrespondentResolutionConflictException(input, exception);
        }
    }

    internal static async Task<CorrespondentResolution> ResolveAsync(
        KennyDb db, string input, CancellationToken cancellationToken, bool create = false, bool keepSeparate = false,
        Core.Access.SignedInUser? caller = null)
    {
        var name = CorrespondentNames.Clean(input);
        var normalized = CorrespondentNames.Normalize(name);
        if (name.Length == 0 || name.Length > 128 || normalized.Length == 0)
            throw new ArgumentException("A correspondent name is required and cannot exceed 128 characters.", nameof(input));
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({normalized}, 0))", cancellationToken)
            .ConfigureAwait(false);
        var named = await ExactAsync(db, name, exactName: true, cancellationToken).ConfigureAwait(false);
        if (named.Count == 1)
            return Resolved(name, normalized, named[0]);
        if (named.Count > 1)
            return new(name, normalized, CorrespondentResolutionKind.Ambiguous, Candidates: named);
        var exact = await ExactAsync(db, normalized, exactName: false, cancellationToken).ConfigureAwait(false);
        if (exact.Count == 1)
            return Resolved(name, normalized, exact[0]);
        if (exact.Count > 1)
            return new(name, normalized, CorrespondentResolutionKind.Ambiguous, Candidates: exact);

        var visible = caller is null ? null : await VisibleIdsAsync(db, caller, cancellationToken).ConfigureAwait(false);
        var similar = await SimilarAsync(db, normalized, name, visible, cancellationToken).ConfigureAwait(false);
        if (similar.Count > 0 && !keepSeparate || !create)
            return similar.Count == 0
                ? new(name, normalized, CorrespondentResolutionKind.New)
                : new(name, normalized, CorrespondentResolutionKind.Ambiguous, Candidates: similar);

        var correspondent = new Correspondent
        {
            Name = name,
            NormalizedName = normalized,
        };
        db.Add(correspondent);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new(
            name, normalized, CorrespondentResolutionKind.Resolved, correspondent.Id, correspondent.Name, true,
            similar);
    }

    public async Task RememberPendingAsync(
        CorrespondentResolution resolution,
        string source,
        string? sourceItemId = null,
        Guid? documentId = null,
        bool keepSeparate = false,
        CancellationToken cancellationToken = default)
    {
        if (!resolution.Created || resolution.CorrespondentId is not int correspondentId
            || resolution.Suggestions.Count == 0)
            return;
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await db.CorrespondentPendingMatches.AnyAsync(pending =>
                pending.CorrespondentId == correspondentId
                && pending.Source == source
                && pending.SourceItemId == sourceItemId
                && pending.InputName == resolution.Input, cancellationToken).ConfigureAwait(false))
            return;
        var pending = new CorrespondentPendingMatch
        {
            CorrespondentId = correspondentId,
            InputName = resolution.Input,
            NormalizedName = resolution.NormalizedInput,
            CandidateIds = [.. resolution.Suggestions.Select(candidate => candidate.CorrespondentId).Distinct().Order()],
            Source = source,
            SourceItemId = sourceItemId,
            DocumentId = documentId,
            State = keepSeparate ? CorrespondentPendingMatchState.KeptSeparate : CorrespondentPendingMatchState.Pending,
            Created = time.GetUtcNow(),
            Resolved = keepSeparate ? time.GetUtcNow() : null,
        };
        db.Add(pending);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (keepSeparate)
            foreach (var candidateId in pending.CandidateIds.Where(id => id != correspondentId).Distinct())
            {
                var left = Math.Min(correspondentId, candidateId);
                var right = Math.Max(correspondentId, candidateId);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO correspondent_match_exclusions (left_correspondent_id, right_correspondent_id, created)
                    VALUES ({left}, {right}, {pending.Created})
                    ON CONFLICT (left_correspondent_id, right_correspondent_id) DO NOTHING
                    """, cancellationToken).ConfigureAwait(false);
            }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<CorrespondentCommandResult> LearnAliasAsync(
        int correspondentId, string name, Core.Access.SignedInUser? caller, CancellationToken cancellationToken)
    {
        var clean = CorrespondentNames.Clean(name);
        var normalized = CorrespondentNames.Normalize(clean);
        if (caller is null || correspondentId <= 0 || clean.Length == 0 || clean.Length > 128 || normalized.Length == 0)
            return new(CorrespondentCommandStatus.Invalid);
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            .ConfigureAwait(false);
        if (!await db.Accounts.AnyAsync(a => a.Id == caller.Id && !a.Disabled
                && a.SecurityStamp == caller.SecurityStamp, cancellationToken).ConfigureAwait(false))
            return new(CorrespondentCommandStatus.Forbidden);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({normalized}, 0))", cancellationToken)
            .ConfigureAwait(false);
        var correspondent = await db.Set<Correspondent>().SingleOrDefaultAsync(
            c => c.Id == correspondentId && c.MergedIntoId == null, cancellationToken).ConfigureAwait(false);
        if (correspondent is null)
            return new(CorrespondentCommandStatus.NotFound);
        if (!caller.IsAdmin && !await DocumentReader.VisibleTo(db, caller)
                .AnyAsync(document => document.CorrespondentId == correspondentId, cancellationToken)
                .ConfigureAwait(false))
            return new(CorrespondentCommandStatus.Forbidden);
        var collision = await db.Set<Correspondent>().AnyAsync(c => c.MergedIntoId == null
                && c.Id != correspondentId && c.NormalizedName == normalized, cancellationToken).ConfigureAwait(false)
            || await CorrespondentConsolidationService.AliasOwnedByOtherAsync(
                db, normalized, [correspondentId], cancellationToken).ConfigureAwait(false);
        if (collision)
            return new(CorrespondentCommandStatus.Conflict);
        if (!await db.Set<CorrespondentAlias>().AnyAsync(a => a.CorrespondentId == correspondentId && a.Name == clean,
                cancellationToken).ConfigureAwait(false))
        {
            db.Add(new CorrespondentAlias
            {
                CorrespondentId = correspondentId,
                Name = clean,
                NormalizedName = normalized,
                Created = time.GetUtcNow(),
            });
            correspondent.Revision++;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new(CorrespondentCommandStatus.Saved);
    }

    public async Task<IReadOnlyList<DocumentDetails.Label>> ListAsync(
        Core.Access.SignedInUser? caller, CancellationToken cancellationToken)
    {
        if (caller is null)
            return [];
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var ids = await DocumentReader.VisibleTo(db, caller).Where(d => d.CorrespondentId != null)
            .Select(d => d.CorrespondentId!.Value).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
        var chains = await CorrespondentChains.LoadAsync(db, cancellationToken).ConfigureAwait(false);
        var activeIds = ids.Select(chains.Active).Distinct().ToList();
        return await db.Set<Correspondent>().AsNoTracking().Where(c => activeIds.Contains(c.Id) && c.MergedIntoId == null)
            .OrderBy(c => c.Name)
            .Select(c => new DocumentDetails.Label(c.Id, c.Name))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    static CorrespondentResolution Resolved(string name, string normalized, CorrespondentCandidate candidate) =>
        new(name, normalized, CorrespondentResolutionKind.Resolved, candidate.CorrespondentId, candidate.Name);

    static async Task<List<CorrespondentCandidate>> ExactAsync(
        KennyDb db, string lookup, bool exactName, CancellationToken cancellationToken)
    {
        var rows = await db.Set<Correspondent>().AsNoTracking()
            .Where(c => exactName
                ? c.Name == lookup || c.Aliases.Any(alias => alias.Name == lookup)
                : c.NormalizedName == lookup || c.Aliases.Any(alias => alias.NormalizedName == lookup))
            .Select(c => new
            {
                c.Id,
                AliasName = c.Aliases.Where(alias => exactName ? alias.Name == lookup : alias.NormalizedName == lookup)
                    .OrderBy(alias => alias.Id).Select(alias => alias.Name).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (rows.Count == 0)
            return [];
        var chains = await CorrespondentChains.LoadAsync(db, cancellationToken).ConfigureAwait(false);
        var activeIds = rows.Select(row => chains.Active(row.Id)).Distinct().ToArray();
        var activeNames = await db.Set<Correspondent>().AsNoTracking().Where(c => activeIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name }).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.GroupBy(row => chains.Active(row.Id)).Select(group =>
        {
            var alias = group.Select(row => row.AliasName).FirstOrDefault(value => value is not null);
            return new CorrespondentCandidate(
                group.Key,
                activeNames.GetValueOrDefault(group.Key, ""),
                CorrespondentMatchStrength.Exact,
                alias is null ? (exactName ? "Exact canonical name" : "Exact normalized canonical name")
                    : exactName ? "Exact alias" : "Exact normalized alias",
                1);
        }).OrderBy(candidate => candidate.Name, StringComparer.Ordinal).Take(MaximumCandidates)];
    }

    static async Task<List<CorrespondentCandidate>> SimilarAsync(
        KennyDb db, string normalized, string input, HashSet<int>? visible, CancellationToken cancellationToken)
    {
        if (normalized.Length < 4)
            return [];
        var rows = await db.Database.SqlQuery<SimilarRow>($"""
            WITH RECURSIVE chain AS (
                SELECT c.id, c.id AS active_id, c.merged_into_id AS parent_id, 0 AS depth
                FROM correspondents AS c
                UNION ALL
                SELECT chain.id, c.id, c.merged_into_id, chain.depth + 1
                FROM chain
                JOIN correspondents AS c ON c.id = chain.parent_id
                WHERE chain.depth < 64
            ), roots AS (
                SELECT id, active_id FROM chain WHERE parent_id IS NULL
            ), names AS MATERIALIZED (
                SELECT c.id AS active_id, c.id AS correspondent_id, c.name, c.normalized_name
                FROM correspondents AS c
                WHERE c.merged_into_id IS NULL AND c.normalized_name <> {normalized}
                UNION ALL
                SELECT roots.active_id, a.correspondent_id, a.name, a.normalized_name
                FROM correspondent_aliases AS a
                JOIN roots ON roots.id = a.correspondent_id
                WHERE a.normalized_name <> {normalized}
            ), scored AS (
                SELECT names.*,
                    greatest(similarity(normalized_name, {normalized}),
                        word_similarity({normalized}, normalized_name),
                        word_similarity(normalized_name, {normalized})) AS score
                FROM names
                WHERE normalized_name % {normalized}
                    OR normalized_name <% {normalized}
                    OR normalized_name %> {normalized}
            )
            SELECT active_id AS correspondent_id, name, normalized_name, score
            FROM scored
            WHERE score >= {CandidateThreshold}
            ORDER BY score DESC, active_id, name
            LIMIT {MaximumCandidates * 16}
            """).ToListAsync(cancellationToken).ConfigureAwait(false);
        rows = visible is null
            ? rows
            : [.. rows.Where(row => visible.Contains(row.CorrespondentId))];
        if (rows.Count == 0)
            return [];

        var ids = rows.Select(row => row.CorrespondentId).Distinct().ToArray();
        var names = await db.Set<Correspondent>().AsNoTracking().Where(c => ids.Contains(c.Id))
            .Select(c => new { c.Id, c.Name }).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken)
            .ConfigureAwait(false);
        var inputTokens = CorrespondentNames.Tokens(input);
        var found = rows.Where(row => names.ContainsKey(row.CorrespondentId))
            .GroupBy(row => row.CorrespondentId)
            .Select(group =>
            {
                var best = group.OrderByDescending(row => row.Score).ThenBy(row => row.Name, StringComparer.Ordinal).First();
                var tokens = CorrespondentNames.Tokens(best.Name);
                var intersection = inputTokens.Intersect(tokens, StringComparer.Ordinal).Count();
                var overlap = inputTokens.Length + tokens.Length == 0
                    ? 0
                    : 2d * intersection / (inputTokens.Length + tokens.Length);
                var suffixOnly = WithoutSuffix(input) == WithoutSuffix(best.Name);
                var strength = best.Score >= 0.82 || overlap >= 0.9 || suffixOnly
                    ? CorrespondentMatchStrength.Strong
                    : CorrespondentMatchStrength.Possible;
                var reason = suffixOnly
                    ? "Same name apart from company suffix"
                    : overlap >= 0.9
                        ? "Same significant name tokens"
                        : "Similar spelling";
                return new
                {
                    Candidate = new CorrespondentCandidate(
                        best.CorrespondentId, names[best.CorrespondentId], strength, reason, best.Score),
                };
            })
            .Select(row => row.Candidate)
            .OrderByDescending(candidate => candidate.Strength)
            .ThenByDescending(candidate => candidate.Similarity)
            .ThenBy(candidate => candidate.Name, StringComparer.Ordinal)
            .Take(MaximumCandidates)
            .ToList();
        return found;
    }

    static string WithoutSuffix(string name)
    {
        var suffixes = new HashSet<string>(StringComparer.Ordinal)
        {
            "ag", "gmbh", "kg", "ohg", "ug", "haftungsbeschraenkt", "inc", "ltd", "llc",
        };
        return string.Concat(CorrespondentNames.Tokens(name)
            .Where(token => !suffixes.Contains(token))
            .Select(Text.Casefold));
    }

    static async Task<HashSet<int>> VisibleIdsAsync(
        KennyDb db, Core.Access.SignedInUser caller, CancellationToken cancellationToken) =>
        [.. await DocumentReader.VisibleTo(db, caller).Where(document => document.CorrespondentId != null)
            .Select(document => document.CorrespondentId!.Value).Distinct().ToListAsync(cancellationToken)
            .ConfigureAwait(false)];

    sealed class SimilarRow
    {
        public int CorrespondentId { get; set; }
        public required string Name { get; set; }
        public required string NormalizedName { get; set; }
        public double Score { get; set; }
    }
}

public sealed class CorrespondentResolutionConflictException(string name, Exception? innerException = null)
    : InvalidOperationException($"The correspondent '{name}' changed while it was being resolved.", innerException);
