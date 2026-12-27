using Kenny.Core.Access;
using Kenny.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Documents;

/// <summary>Builds bounded, on-demand duplicate pairs without fuzzy-merging or transitive grouping.</summary>
public sealed class CorrespondentDuplicateService(IDbContextFactory<KennyDb> databases)
{
    const int DefaultLimit = 60;
    const int MaximumLimit = 200;
    const double MinimumSimilarity = 0.42;

    public async Task<IReadOnlyList<CorrespondentDuplicateGroup>> GetAsync(
        SignedInUser? caller, CancellationToken cancellationToken, int limit = DefaultLimit)
    {
        if (caller is null || limit is < 1 or > MaximumLimit)
            return [];
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        if (!await db.Accounts.AsNoTracking().AnyAsync(a => a.Id == caller.Id && !a.Disabled && a.IsAdmin
                && a.SecurityStamp == caller.SecurityStamp, cancellationToken).ConfigureAwait(false))
            return [];

        var pairs = await db.Database.SqlQuery<Pair>($"""
            WITH excluded AS (
                SELECT DISTINCT least(COALESCE(l.merged_into_id, l.id), COALESCE(r.merged_into_id, r.id)) AS left_id,
                    greatest(COALESCE(l.merged_into_id, l.id), COALESCE(r.merged_into_id, r.id)) AS right_id
                FROM correspondent_match_exclusions x
                JOIN correspondents l ON l.id = x.left_correspondent_id
                JOIN correspondents r ON r.id = x.right_correspondent_id
            ), ordered AS MATERIALIZED (
                SELECT id, normalized_name,
                    lag(id) OVER names AS previous_id,
                    lag(normalized_name) OVER names AS previous_name
                FROM correspondents
                WHERE merged_into_id IS NULL
                WINDOW names AS (ORDER BY normalized_name, id)
            ), canonical_pairs AS MATERIALIZED (
                SELECT least(id, previous_id) AS first_id, greatest(id, previous_id) AS second_id,
                    normalized_name = previous_name AS exact,
                    greatest(similarity(normalized_name, previous_name),
                        word_similarity(normalized_name, previous_name),
                        word_similarity(previous_name, normalized_name)) AS score
                FROM ordered
                WHERE previous_id IS NOT NULL
            ), alias_pairs AS MATERIALIZED (
                SELECT least(COALESCE(ac.merged_into_id, ac.id), COALESCE(bc.merged_into_id, bc.id)) AS first_id,
                    greatest(COALESCE(ac.merged_into_id, ac.id), COALESCE(bc.merged_into_id, bc.id)) AS second_id,
                    true AS exact, 1::double precision AS score
                FROM correspondent_aliases a
                JOIN correspondent_aliases b ON b.id > a.id AND b.normalized_name = a.normalized_name
                JOIN correspondents ac ON ac.id = a.correspondent_id AND ac.merged_into_id IS NULL
                JOIN correspondents bc ON bc.id = b.correspondent_id AND bc.merged_into_id IS NULL
                WHERE ac.id <> bc.id
            ), mixed_pairs AS MATERIALIZED (
                SELECT a.id AS first_id, c.id AS second_id, true AS exact, 1::double precision AS score
                FROM correspondents a
                JOIN correspondent_aliases b ON b.normalized_name = a.normalized_name
                JOIN correspondents c ON c.id = b.correspondent_id AND c.merged_into_id IS NULL
                WHERE a.merged_into_id IS NULL AND a.id <> c.id
            ), pairs AS (
                SELECT first_id, second_id, exact, score FROM canonical_pairs
                UNION ALL
                SELECT least(first_id, second_id), greatest(first_id, second_id), exact, score FROM alias_pairs
                UNION ALL
                SELECT least(first_id, second_id), greatest(first_id, second_id), exact, score FROM mixed_pairs
            )
            SELECT first_id, second_id, bool_or(exact) AS exact, max(score) AS score
            FROM pairs
            WHERE (exact OR score >= {MinimumSimilarity})
                AND first_id <> second_id
                AND NOT EXISTS (
                    SELECT 1 FROM excluded x WHERE x.left_id = first_id AND x.right_id = second_id
                )
            GROUP BY first_id, second_id
            ORDER BY bool_or(exact) DESC, max(score) DESC, first_id, second_id
            LIMIT {limit}
            """).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (pairs.Count == 0)
            return [];

        var ids = pairs.SelectMany(pair => new[] { pair.FirstId, pair.SecondId }).Distinct().ToArray();
        var identities = await db.Set<Correspondent>().AsNoTracking().Include(c => c.Aliases)
            .Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken).ConfigureAwait(false);
        var counts = await db.Documents.AsNoTracking().Where(d => d.CorrespondentId != null && ids.Contains(d.CorrespondentId.Value))
            .GroupBy(d => d.CorrespondentId!.Value)
            .Select(group => new { Id = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Id, row => row.Count, cancellationToken).ConfigureAwait(false);
        var aliases = await AliasesAsync(db, ids, cancellationToken).ConfigureAwait(false);

        return [.. pairs.Select(pair =>
        {
            var first = identities[pair.FirstId];
            var second = identities[pair.SecondId];
            var reason = Reason(pair, first.Name, second.Name);
            var strength = pair.Exact || reason is CorrespondentDuplicateReason.LegalSuffix
                ? CorrespondentMatchStrength.Strong
                : CorrespondentMatchStrength.Possible;
            return new CorrespondentDuplicateGroup(
                Member(first, counts, aliases),
                Member(second, counts, aliases),
                strength,
                reason);
        })];
    }

    public async Task<IReadOnlyList<CorrespondentManagementItem>> ListAsync(
        SignedInUser? caller, CancellationToken cancellationToken)
    {
        if (caller is null)
            return [];
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        if (!await IsAdminAsync(db, caller, cancellationToken).ConfigureAwait(false))
            return [];
        var identities = await db.Set<Correspondent>().AsNoTracking().Where(c => c.MergedIntoId == null)
            .Include(c => c.Aliases).OrderBy(c => c.Name).ToListAsync(cancellationToken).ConfigureAwait(false);
        var ids = identities.Select(c => c.Id).ToArray();
        var counts = await db.Documents.Where(d => d.CorrespondentId != null && ids.Contains(d.CorrespondentId.Value))
            .GroupBy(d => d.CorrespondentId!.Value)
            .Select(group => new { Id = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Id, row => row.Count, cancellationToken).ConfigureAwait(false);
        var aliases = await AliasesAsync(db, ids, cancellationToken).ConfigureAwait(false);
        return [.. identities.Select(c => new CorrespondentManagementItem(
            c.Id, c.Name, counts.GetValueOrDefault(c.Id),
            aliases.GetValueOrDefault(c.Id, [])))];
    }

    public async Task<IReadOnlyList<CorrespondentDocumentPreview>> PreviewAsync(
        IReadOnlyCollection<int> correspondentIds, SignedInUser? caller, CancellationToken cancellationToken)
    {
        if (caller is null || correspondentIds.Count is < 1 or > 100)
            return [];
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        if (!await IsAdminAsync(db, caller, cancellationToken).ConfigureAwait(false))
            return [];
        return await db.Documents.AsNoTracking().Where(d =>
                d.CorrespondentId != null && correspondentIds.Contains(d.CorrespondentId.Value))
            .OrderByDescending(d => d.DocumentDate).ThenBy(d => d.Id).Take(12)
            .Select(d => new CorrespondentDocumentPreview(d.Id, d.Title, d.DocumentDate, d.CorrespondentId!.Value))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    static Task<bool> IsAdminAsync(KennyDb db, SignedInUser caller, CancellationToken cancellationToken) =>
        db.Accounts.AsNoTracking().AnyAsync(a => a.Id == caller.Id && !a.Disabled && a.IsAdmin
            && a.SecurityStamp == caller.SecurityStamp, cancellationToken);

    static CorrespondentDuplicateMember Member(
        Correspondent correspondent, IReadOnlyDictionary<int, int> counts,
        IReadOnlyDictionary<int, IReadOnlyList<string>> aliases) =>
        new(correspondent.Id, correspondent.Name, counts.GetValueOrDefault(correspondent.Id),
            aliases.GetValueOrDefault(correspondent.Id, []));

    static async Task<Dictionary<int, IReadOnlyList<string>>> AliasesAsync(
        KennyDb db, int[] activeIds, CancellationToken cancellationToken)
    {
        var rows = await db.Set<CorrespondentAlias>().AsNoTracking()
            .Join(db.Set<Correspondent>(), alias => alias.CorrespondentId, correspondent => correspondent.Id,
                (alias, correspondent) => new
                {
                    CorrespondentId = correspondent.MergedIntoId ?? correspondent.Id,
                    alias.Name,
                })
            .Where(row => activeIds.Contains(row.CorrespondentId))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var historical = await db.Set<Correspondent>().AsNoTracking()
            .Where(correspondent => correspondent.MergedIntoId != null
                && activeIds.Contains(correspondent.MergedIntoId.Value))
            .Select(correspondent => new
            {
                CorrespondentId = correspondent.MergedIntoId!.Value,
                correspondent.Name,
            }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(row => (row.CorrespondentId, row.Name))
            .Concat(historical.Select(row => (row.CorrespondentId, row.Name)))
            .GroupBy(row => row.CorrespondentId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)[.. group.Select(row => row.Name)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]);
    }

    static CorrespondentDuplicateReason Reason(Pair pair, string first, string second)
    {
        if (pair.Exact)
            return CorrespondentNames.Clean(first) == CorrespondentNames.Clean(second)
                ? CorrespondentDuplicateReason.Alias
                : CorrespondentDuplicateReason.Formatting;
        if (WithoutLegalSuffix(first) == WithoutLegalSuffix(second))
            return CorrespondentDuplicateReason.LegalSuffix;
        var firstTokens = CorrespondentNames.Tokens(first);
        var secondTokens = CorrespondentNames.Tokens(second);
        if (firstTokens.Order(StringComparer.Ordinal).SequenceEqual(
                secondTokens.Order(StringComparer.Ordinal), StringComparer.Ordinal))
            return CorrespondentDuplicateReason.ReorderedTokens;
        return CorrespondentDuplicateReason.SimilarSpelling;
    }

    static string WithoutLegalSuffix(string value) =>
        string.Concat(CorrespondentNames.Tokens(value).Where(token => !LegalSuffixes.Contains(token)));

    static readonly HashSet<string> LegalSuffixes = new(StringComparer.Ordinal)
    {
        "ag", "gmbh", "kg", "ohg", "ug", "haftungsbeschraenkt", "inc", "ltd", "llc",
    };

    sealed class Pair
    {
        public int FirstId { get; set; }
        public int SecondId { get; set; }
        public bool Exact { get; set; }
        public double Score { get; set; }
    }
}
