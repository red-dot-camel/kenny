using System.Text.RegularExpressions;
using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Data;
using Kenny.Core.Maintenance;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace Kenny.Core.Documents;

/// <summary>
/// Finds archive documents by what a person remembers, with PostgreSQL alone, and optionally fuses the result with
/// semantic retrieval. Every path applies the same access rules and filters (docs/design.md, "Classic archive search").
/// </summary>
public sealed partial class DocumentSearch(
    IDbContextFactory<KennyDb> databases,
    AiTaskEmbeddings? embeddings = null,
    OperationGate? gate = null)
{
    const int RankFusionConstant = 60;
    const int MinimumCandidatePool = 400;
    const int SourcesPerDocument = 4;

    // With fewer direct matches of a single word than this, similar words are tried as well.
    const int EnoughMatches = 3;
    const int ExactTitleScore = 50;
    const int ExactCorrespondentScore = 40;
    const int MaximumTextLength = 256;

    static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(20);

    /// <summary>Returns a bounded page of visible results, with the same access and filters for every rank.</summary>
    public async Task<IReadOnlyList<DocumentSearchHit>> SearchAsync(
        DocumentSearchRequest request, SignedInUser? caller, CancellationToken cancellationToken)
        => await SearchAsync(request, caller, includeSemantic: true, cancellationToken).ConfigureAwait(false);

    /// <summary>Returns a bounded page, optionally supplementing classic matches with semantic retrieval.</summary>
    public async Task<IReadOnlyList<DocumentSearchHit>> SearchAsync(
        DocumentSearchRequest request, SignedInUser? caller, bool includeSemantic, CancellationToken cancellationToken)
        => (await FindAsync(request, caller, includeSemantic, cancellationToken).ConfigureAwait(false)).Hits;

    /// <summary>Returns a bounded page with the number of all visible results and how closely they match.</summary>
    public async Task<DocumentSearchResult> FindAsync(
        DocumentSearchRequest request, SignedInUser? caller, bool includeSemantic, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (caller is null)
            return DocumentSearchResult.Empty;

        var text = request.Text?.Trim() ?? "";
        Validate(request, text);
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.Database.SetCommandTimeout(s_timeout);
        request = await ResolveCorrespondentAsync(db, request, cancellationToken).ConfigureAwait(false);
        var documents = Filter(DocumentReader.VisibleTo(db, caller), request);
        if (text.Length == 0)
            return await BrowseAsync(documents, request, cancellationToken).ConfigureAwait(false);

        ClassicResult classic;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            // PostgreSQL does not know that comparing a stored vector costs far more than looking up its index, and would
            // scan every page for a common word. No statement here runs long enough to profit from compilation.
            await db.Database.ExecuteSqlRawAsync("SET LOCAL enable_seqscan = off; SET LOCAL jit = off;", cancellationToken).ConfigureAwait(false);
            classic = await ClassicAsync(db, documents, text, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        IReadOnlyList<Candidate> candidates = classic.Candidates;
        if (includeSemantic)
        {
            var pool = CandidatePool(request);
            var semantic = await SemanticCandidatesAsync(db, documents, text, pool, cancellationToken).ConfigureAwait(false);
            if (semantic.Count > 0)
                candidates = Fuse([.. ByRelevance(candidates).Take(pool)], semantic, exactFirst: classic.Plan.Essential != 0);
        }

        var sorted = request.Sort switch
        {
            DocumentSearchSort.Relevance => ByRelevance(candidates),
            DocumentSearchSort.Newest => candidates
                .OrderBy(candidate => candidate.DocumentDate is null)
                .ThenByDescending(candidate => candidate.DocumentDate)
                .ThenBy(candidate => candidate.DocumentId),
            DocumentSearchSort.Oldest => candidates
                .OrderBy(candidate => candidate.DocumentDate is null)
                .ThenBy(candidate => candidate.DocumentDate)
                .ThenBy(candidate => candidate.DocumentId),
            DocumentSearchSort.Title => candidates
                .OrderBy(candidate => candidate.Title)
                .ThenBy(candidate => candidate.DocumentId),
            _ => throw new ArgumentOutOfRangeException(nameof(request)),
        };
        var page = sorted.Skip(request.Offset).Take(request.Limit).ToArray();
        var passages = await PassagesAsync(db, documents, page, classic.Plan, cancellationToken).ConfigureAwait(false);
        return new(
            [.. page.Select(c => new DocumentSearchHit(c.DocumentId, c.Title, c.DocumentDate, passages.GetValueOrDefault(c.DocumentId) ?? c.Excerpt))],
            candidates.Count,
            classic.Precision);
    }

    // Among equal matches, a person more often wants the recent document.
    static IOrderedEnumerable<Candidate> ByRelevance(IEnumerable<Candidate> candidates) => candidates
        .OrderBy(candidate => candidate.Close)
        .ThenByDescending(candidate => candidate.Score)
        .ThenByDescending(candidate => candidate.DocumentDate ?? DateOnly.MinValue)
        .ThenBy(candidate => candidate.DocumentId);

    static async Task<DocumentSearchResult> BrowseAsync(
        IQueryable<Document> documents, DocumentSearchRequest request, CancellationToken cancellationToken)
    {
        var ordered = request.Sort switch
        {
            DocumentSearchSort.Relevance => documents.OrderBy(d => d.Id),
            DocumentSearchSort.Newest => documents.OrderBy(d => d.DocumentDate == null)
                .ThenByDescending(d => d.DocumentDate).ThenBy(d => d.Id),
            DocumentSearchSort.Oldest => documents.OrderBy(d => d.DocumentDate == null)
                .ThenBy(d => d.DocumentDate).ThenBy(d => d.Id),
            DocumentSearchSort.Title => documents.OrderBy(d => d.Title).ThenBy(d => d.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(request)),
        };
        var page = await ordered.Skip(request.Offset).Take(request.Limit)
            .Select(d => new { d.Id, d.Title, d.DocumentDate })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new(
            [.. page.Select(row => new DocumentSearchHit(row.Id, row.Title, row.DocumentDate, null))],
            await documents.CountAsync(cancellationToken).ConfigureAwait(false),
            DocumentSearchPrecision.Direct);
    }

    /// <summary>
    /// Direct matches first. When there are none, or few of a single word, documents with similar words follow; failing
    /// that, those with the parts of an unknown compound, and then those that lack a word. Numbers, dates and quoted
    /// phrases are never given up.
    /// </summary>
    static async Task<ClassicResult> ClassicAsync(
        KennyDb db, IQueryable<Document> documents, string text, CancellationToken cancellationToken)
    {
        var query = SearchQuery.Parse(text);
        var variants = await SearchVocabulary.ExpandAsync(db, query.VaryingWords(), cancellationToken).ConfigureAwait(false);
        query = query.WithoutFillers(variants);
        var plan = new SearchPlan(query, variants, new Dictionary<string, SearchVariants[]>());
        var direct = await ScoreAsync(db, documents, plan, plan.All, cancellationToken).ConfigureAwait(false);
        foreach (var candidate in direct)
        {
            if (SearchText.SameWords(candidate.Title, text))
                candidate.Score += ExactTitleScore;
            if (candidate.Correspondent is { } name && SearchText.SameWords(name, text))
                candidate.Score += ExactCorrespondentScore;
        }
        // Several words that occur together are hardly a typo. One word with few matches can be: another document may be
        // misread in the same way.
        if (direct.Count >= (query.Groups.Count == 1 ? EnoughMatches : 1) || plan.All == plan.Essential)
            return new(direct, plan, DocumentSearchPrecision.Direct);

        plan = await WithCorrectionsAsync(db, query, variants, cancellationToken).ConfigureAwait(false);
        List<Candidate> close;
        if (direct.Count > 0)
            close = await ScoreAsync(db, documents, plan, plan.All, cancellationToken).ConfigureAwait(false);
        else
        {
            var partial = await ScoreAsync(db, documents, plan, plan.Essential, cancellationToken).ConfigureAwait(false);
            close = partial.FindAll(candidate => candidate.Groups == plan.All);
            if (close.Count == 0)
            {
                var found = partial.Aggregate(0, (groups, candidate) => groups | candidate.Groups);
                var divisions = await SearchVocabulary.DivideAsync(
                    db, [.. query.Groups.Where((_, group) => (found & (1 << group)) == 0).SelectMany(terms => terms)
                        .Where(term => term.Kind == SearchTermKind.Word).Select(term => term.Joined)], cancellationToken).ConfigureAwait(false);
                var single = query.Groups.Count == 1;
                if (divisions.Count > 0)
                {
                    query = query.WithDivided(divisions);
                    variants = await SearchVocabulary.ExpandAsync(db, query.VaryingWords(), cancellationToken).ConfigureAwait(false);
                    plan = await WithCorrectionsAsync(db, query, variants, cancellationToken).ConfigureAwait(false);
                    partial = await ScoreAsync(db, documents, plan, plan.Essential, cancellationToken).ConfigureAwait(false);
                    close = partial.FindAll(candidate => candidate.Groups == plan.All);
                }
                // One part of a single word would be a different word.
                if (close.Count == 0 && !single)
                    close = WithMostWords(partial, plan);
            }
        }

        var known = direct.Select(candidate => candidate.DocumentId).ToHashSet();
        close.RemoveAll(candidate => known.Contains(candidate.DocumentId));
        close.ForEach(candidate => candidate.Close = true);
        return new([.. direct, .. close], plan, close.Count == 0 ? DocumentSearchPrecision.Direct
            : direct.Count == 0 ? DocumentSearchPrecision.Close : DocumentSearchPrecision.DirectThenClose);
    }

    static async Task<SearchPlan> WithCorrectionsAsync(
        KennyDb db, SearchQuery query, Dictionary<string, SearchVariants> variants, CancellationToken cancellationToken)
    {
        var corrected = await SearchVocabulary.CorrectAsync(
            db, [.. query.VaryingWords().Select(word => word.Word)], cancellationToken).ConfigureAwait(false);
        var similar = await SearchVocabulary.ExpandAsync(
            db, [.. corrected.Values.SelectMany(words => words).Select(word => (word, ""))], cancellationToken).ConfigureAwait(false);
        return new(query, variants, corrected.ToDictionary(c => c.Key, c => c.Value.Select(word => similar[word]).ToArray()));
    }

    /// <summary>
    /// Documents that lack one word, or the words that no visible document has. When most words are unknown, nothing in
    /// the archive answers the query.
    /// </summary>
    static List<Candidate> WithMostWords(List<Candidate> candidates, SearchPlan plan)
    {
        var words = int.PopCount(plan.All);
        var present = int.PopCount(candidates.Aggregate(0, (groups, candidate) => groups | candidate.Groups));
        var required = Math.Min(present, words - 1);
        return required == 0 || present * 2 < words
            ? []
            : candidates.FindAll(candidate => int.PopCount(candidate.Groups) >= required && (candidate.Groups & plan.Subjects) != 0);
    }

    static async Task<List<Candidate>> ScoreAsync(
        KennyDb db, IQueryable<Document> documents, SearchPlan plan, int required, CancellationToken cancellationToken)
    {
        if (plan.All == 0)
            return [];
        var query =
            from document in documents
            join match in Matches(db, plan, required) on document.Id equals match.DocumentId
            select new Candidate
            {
                DocumentId = document.Id,
                Title = document.Title,
                DocumentDate = document.DocumentDate,
                Correspondent = document.Correspondent == null ? null : document.Correspondent.Name,
                Groups = match.Groups,
                Score = match.Score,
            };
        return await query.ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    async Task<List<Candidate>> SemanticCandidatesAsync(
        KennyDb db,
        IQueryable<Document> documents,
        string text,
        int limit,
        CancellationToken cancellationToken)
    {
        // A restore locks the vectors for minutes while it builds their index; the words are searched all the same.
        if (embeddings is not { Enabled: true } || gate is { IsBackgroundPaused: true })
            return [];
        var model = embeddings.Model;
        var hasVectors =
            from embedding in db.DocumentEmbeddings
            join document in documents on embedding.DocumentId equals document.Id
            where embedding.Model == model
            select embedding.Id;
        if (!await hasVectors.AnyAsync(cancellationToken).ConfigureAwait(false))
            return [];

        var generated = await embeddings.GenerateAsync(
            [text],
            new AiTaskSource(Source: "research", SourceItemId: "embedding-query", SourcePart: 1),
            cancellationToken).ConfigureAwait(false);
        if (generated.Failure is not null)
            return [];
        var query = new Vector(generated.Vectors[0].ToArray());
        var sources =
            from embedding in db.DocumentEmbeddings
            join document in documents on embedding.DocumentId equals document.Id
            where embedding.Model == model
                && (embedding.PageId != null || embedding.DocumentRevision == document.Revision)
                && (embedding.PageId == null || db.Set<DocumentPageText>().Any(source =>
                    source.PageId == embedding.PageId && source.Engine == embedding.Engine))
            select new
            {
                embedding.DocumentId,
                document.Title,
                document.DocumentDate,
                document.Summary,
                embedding.SourceId,
                embedding.PageId,
                embedding.Engine,
                PageNumber = embedding.PageId == null ? (int?)null
                    : db.Set<DocumentPage>().Where(page => page.Id == embedding.PageId)
                        .Select(page => (int?)page.Number).Single(),
                Body = embedding.PageId == null
                    ? document.Title + "\n" + document.Summary
                    : db.Set<DocumentPageText>()
                        .Where(source => source.PageId == embedding.PageId && source.Engine == embedding.Engine)
                        .Select(source => source.Text).Single(),
                Distance = embedding.Vector.CosineDistance(query),
            };
        var rows = await sources.OrderBy(row => row.Distance)
            .ThenBy(row => row.DocumentId).ThenBy(row => row.SourceId)
            .Take(Math.Min(int.MaxValue / SourcesPerDocument, limit) * SourcesPerDocument)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.GroupBy(row => row.DocumentId)
            .Select(group => group.OrderBy(row => row.Distance).ThenBy(row => row.SourceId).First())
            .OrderBy(row => row.Distance).ThenBy(row => row.DocumentId)
            .Take(limit)
            .Select(row => new Candidate
            {
                DocumentId = row.DocumentId,
                Title = row.Title,
                DocumentDate = row.DocumentDate,
                Excerpt = new(row.PageId, row.PageNumber, [new(Excerpt(row.Body), false)]) { IsComplete = true },
                Score = 1 - row.Distance,
            }).ToList();
    }

    static Candidate[] Fuse(IReadOnlyList<Candidate> classic, IReadOnlyList<Candidate> semantic, bool exactFirst)
    {
        var merged = new Dictionary<Guid, Candidate>();
        for (var index = 0; index < classic.Count; index++)
        {
            var candidate = classic[index];
            candidate.Score = RankContribution(index) + (exactFirst ? 1 : 0);
            merged[candidate.DocumentId] = candidate;
        }
        for (var index = 0; index < semantic.Count; index++)
        {
            var candidate = semantic[index];
            var contribution = RankContribution(index);
            if (merged.TryGetValue(candidate.DocumentId, out var existing))
            {
                existing.Score += contribution;
                existing.Excerpt = candidate.Excerpt;
            }
            else
            {
                candidate.Score = contribution;
                merged[candidate.DocumentId] = candidate;
            }
        }
        foreach (var candidate in merged.Values)
            candidate.Close = false;
        return [.. merged.Values];
    }

    static double RankContribution(int zeroBasedRank) => 1d / (RankFusionConstant + zeroBasedRank + 1);

    static IQueryable<Document> Filter(IQueryable<Document> documents, DocumentSearchRequest request)
    {
        if (request.DocumentIds.Count > 0)
        {
            var selection = request.DocumentIds.Distinct().ToArray();
            documents = documents.Where(d => selection.Contains(d.Id));
        }
        if (request.CorrespondentId is int correspondent)
            documents = documents.Where(d => d.CorrespondentId == correspondent);
        if (request.TypeId is int type)
            documents = documents.Where(d => d.TypeId == type);
        if (request.FromDate is DateOnly from)
            documents = documents.Where(d => d.DocumentDate >= from);
        if (request.ThroughDate is DateOnly through)
            documents = documents.Where(d => d.DocumentDate <= through);
        foreach (var tag in request.TagIds.Distinct())
            documents = documents.Where(d => d.Tags.Any(t => t.Id == tag));
        foreach (var range in request.NumericRanges)
        {
            var (fieldId, minimum, maximum, currency) = range;
            var wholePossible = currency is null && (minimum is null || minimum <= long.MaxValue)
                && (maximum is null || maximum >= long.MinValue);
            var lower = (long)Math.Clamp(decimal.Ceiling(minimum ?? long.MinValue), long.MinValue, long.MaxValue);
            var upper = (long)Math.Clamp(decimal.Floor(maximum ?? long.MaxValue), long.MinValue, long.MaxValue);
            documents = documents.Where(d => d.Fields.Any(f => f.FieldId == fieldId &&
                ((wholePossible && f.WholeNumber != null && f.WholeNumber >= lower && f.WholeNumber <= upper) ||
                (f.Number != null && f.Currency == currency &&
                    (minimum == null || f.Number >= minimum) && (maximum == null || f.Number <= maximum)))));
        }
        return documents;
    }

    static void Validate(DocumentSearchRequest request, string text)
    {
        if (text.Length > MaximumTextLength || text.AsSpan().ContainsAny('\0', '\u0001', '\u0002') ||
            request.Limit is < 1 or > 100 || request.Offset < 0 ||
            request.DocumentIds.Any(id => id == Guid.Empty) || request.DocumentIds.Count > 10_000 ||
            request.FromDate > request.ThroughDate || !Enum.IsDefined(request.Sort) ||
            request.NumericRanges.Any(r => r.FieldId <= 0 || r.Minimum > r.Maximum ||
                (r.Currency is not null && !CurrencyCode().IsMatch(r.Currency))))
            throw new ArgumentException("Invalid archive search criteria.", nameof(request));
    }

    /// <summary>
    /// Scores every document that contains the required groups and no excluded term. Each group counts once per field,
    /// so a long document gains nothing from repeating a word, and words may be spread over its fields and pages.
    /// Each OFFSET 0 keeps a lookup separate, so that it goes through the word index. PostgreSQL would otherwise combine
    /// them in ways that compare every page with every lookup. Materialized, because the planner would otherwise compute
    /// the scores again for each document that passes the filters.
    /// </summary>
    internal static IQueryable<RankedMatch> Matches(KennyDb db, SearchPlan plan, int required)
    {
        var (groups, factors, fixedScores, queries) = Columns(plan.Probes);
        var (textGroups, textFactors, textFixedScores, textQueries) = Columns(plan.TextProbes);
        var days = plan.Values.Where(value => value.Term.Days is not null).ToArray();
        var dayGroups = days.Select(value => value.Group).ToArray();
        var from = days.Select(value => value.Term.Days.GetValueOrDefault().From).ToArray();
        var through = days.Select(value => value.Term.Days.GetValueOrDefault().Through).ToArray();
        var months = plan.Values.Where(value => value.Term.Month is not null).ToArray();
        var monthGroups = months.Select(value => value.Group).ToArray();
        var monthNumbers = months.Select(value => value.Term.Month.GetValueOrDefault()).ToArray();
        var amounts = plan.Values.Where(value => value.Term.Amount is not null).ToArray();
        var amountGroups = amounts.Select(value => value.Group).ToArray();
        var numbers = amounts.Select(value => value.Term.Amount.GetValueOrDefault()).ToArray();
        var excluded = 1 << SearchPlan.ExcludedGroup;
        return db.Database.SqlQuery<RankedMatch>($"""
            WITH probes AS MATERIALIZED (
                SELECT grp, factor, fixed, query::tsquery AS query
                FROM unnest({groups}, {factors}, {fixedScores}, {queries}) AS p(grp, factor, fixed, query)
            ), text_probes AS MATERIALIZED (
                SELECT grp, factor, fixed, query::tsquery AS query
                FROM unnest({textGroups}, {textFactors}, {textFixedScores}, {textQueries}) AS p(grp, factor, fixed, query)
            ), hits AS (
                SELECT p.grp, d.id AS document_id, 'own' AS field,
                    p.fixed + p.factor * (CASE WHEN found.title THEN 25 ELSE 0 END + CASE WHEN found.summary THEN 10 ELSE 0 END) AS score
                FROM probes AS p CROSS JOIN LATERAL (SELECT o.id, o.search FROM documents AS o WHERE o.search @@ p.query OFFSET 0) AS d
                CROSS JOIN LATERAL (
                    SELECT ts_filter(d.search, ARRAY['a'::"char"]) @@ p.query AS title, ts_filter(d.search, ARRAY['b'::"char"]) @@ p.query AS summary
                ) AS found
                WHERE found.title OR found.summary
                UNION ALL
                SELECT p.grp, d.id, 'correspondent', p.fixed + p.factor * 20
                FROM probes AS p JOIN correspondents AS c ON c.search @@ p.query JOIN documents AS d ON d.correspondent_id = c.id
                UNION ALL
                SELECT p.grp, d.id, 'correspondent', p.fixed + p.factor * 18
                FROM probes AS p JOIN correspondent_aliases AS a ON a.search @@ p.query
                JOIN correspondents AS c ON c.id = a.correspondent_id
                JOIN documents AS d ON d.correspondent_id = COALESCE(c.merged_into_id, c.id)
                UNION ALL
                SELECT p.grp, d.id, 'type', p.fixed + p.factor * 12
                FROM probes AS p JOIN document_types AS t ON t.search @@ p.query JOIN documents AS d ON d.type_id = t.id
                UNION ALL
                SELECT p.grp, l.document_id, 'tag', p.fixed + p.factor * 15
                FROM probes AS p JOIN document_tags AS t ON t.search @@ p.query JOIN document_tag_links AS l ON l.tag_id = t.id
                UNION ALL
                SELECT p.grp, v.document_id, 'field', p.fixed + p.factor * 15
                FROM probes AS p CROSS JOIN LATERAL (SELECT f.document_id FROM document_field_values AS f WHERE f.search @@ p.query OFFSET 0) AS v
                UNION ALL
                SELECT p.grp, l.document_id, 'file', p.fixed + p.factor * 5
                FROM probes AS p JOIN jobs AS j ON j.search @@ p.query JOIN document_jobs AS l ON l.job_id = j.id
                UNION ALL
                SELECT found.grp, g.document_id, 'text', found.score
                FROM (
                    SELECT p.grp, t.page_id, max(p.fixed + p.factor * 3) AS score
                    FROM text_probes AS p CROSS JOIN LATERAL (SELECT w.page_id FROM document_page_texts AS w WHERE w.search @@ p.query OFFSET 0) AS t
                    GROUP BY p.grp, t.page_id
                ) AS found JOIN document_pages AS g ON g.id = found.page_id
                UNION ALL
                SELECT p.grp, d.id, 'text', p.fixed + p.factor * 3
                FROM text_probes AS p CROSS JOIN LATERAL (SELECT o.id FROM documents AS o WHERE o.search_source @@ p.query OFFSET 0) AS d
                UNION ALL
                SELECT v.grp, d.id, 'date', 20
                FROM unnest({dayGroups}, {from}, {through}) AS v(grp, first, last) JOIN documents AS d ON d.document_date BETWEEN v.first AND v.last
                UNION ALL
                SELECT v.grp, d.id, 'date', 20
                FROM unnest({monthGroups}, {monthNumbers}) AS v(grp, month) JOIN documents AS d ON extract(month FROM d.document_date) = v.month
                UNION ALL
                SELECT v.grp, f.document_id, 'amount', 100
                FROM unnest({amountGroups}, {numbers}) AS v(grp, amount) JOIN document_field_values AS f ON f.number = v.amount
            ), best AS (
                SELECT grp, document_id, field, max(score) AS score FROM hits GROUP BY grp, document_id, field
            ), scored AS MATERIALIZED (
                SELECT document_id, bit_or(1 << grp) AS groups, sum(score)::double precision AS score
                FROM best GROUP BY document_id
                HAVING bit_or(1 << grp) & {excluded} = 0 AND bit_or(1 << grp) & {required} = {required}
            )
            SELECT document_id, groups, score FROM scored
            """);
    }

    static async Task<DocumentSearchRequest> ResolveCorrespondentAsync(
        KennyDb db, DocumentSearchRequest request, CancellationToken cancellationToken)
    {
        if (request.CorrespondentId is not int id)
            return request;
        var active = await db.Set<Correspondent>().AsNoTracking().Where(c => c.Id == id)
            .Select(c => (int?)(c.MergedIntoId ?? c.Id)).SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return active is null ? request : request with { CorrespondentId = active.Value };
    }

    static (int[] Groups, double[] Factors, double[] FixedScores, string[] Queries) Columns(IReadOnlyList<SearchProbe> probes) =>
        ([.. probes.Select(p => p.Group)], [.. probes.Select(p => p.Factor)], [.. probes.Select(p => p.Fixed)], [.. probes.Select(p => p.Query)]);

    /// <summary>The passage that shows best why each result matched, taken from its text or else its title and summary.</summary>
    static async Task<Dictionary<Guid, DocumentSearchHit.Passage>> PassagesAsync(
        KennyDb db, IQueryable<Document> documents, IReadOnlyList<Candidate> page, SearchPlan plan, CancellationToken cancellationToken)
    {
        var passages = new Dictionary<Guid, DocumentSearchHit.Passage>();
        var ids = page.Where(candidate => candidate.Groups != 0).Select(candidate => candidate.DocumentId).ToArray();
        if (ids.Length == 0)
            return passages;
        var pages = await documents.Join(MatchingPages(db, plan, ids), d => d.Id, p => p.DocumentId, (_, p) => p)
            .ToDictionaryAsync(p => p.DocumentId, cancellationToken).ConfigureAwait(false);
        var own = await documents.Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, d.Title, d.Summary })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var groups = page.ToDictionary(candidate => candidate.DocumentId, candidate => int.PopCount(candidate.Groups));
        var unexplained = new List<Guid>();
        foreach (var document in own)
        {
            var text = pages.GetValueOrDefault(document.Id);
            var fromPage = text is null ? null : plan.Highlights.Passage(text.Body);
            var fromOwn = plan.Highlights.Passage(document.Title + "\n" + document.Summary);
            // The title is visible anyway, so a page that says as much is more useful.
            if (text is not null && fromPage is { } found && found.Groups >= (fromOwn?.Groups ?? 0))
                passages[document.Id] = new(text.PageId, text.PageNumber, found.Spans)
                {
                    MatchingPages = text.Pages,
                    IsComplete = found.Groups >= groups[document.Id],
                };
            else if (fromOwn is { } described)
                passages[document.Id] = new(null, null, described.Spans) { MatchingPages = text?.Pages ?? 0 };
            else
                unexplained.Add(document.Id);
        }
        if (unexplained.Count == 0)
            return passages;
        // Retained text of an imported document has no pages.
        var sources = await db.Database.SqlQuery<SourceText>($"""
            SELECT id, source_metadata_json ->> 'Content' AS body FROM documents WHERE id = ANY({unexplained.ToArray()})
            """).Join(documents, source => source.Id, d => d.Id, (source, _) => source).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var source in sources)
            if (source.Body is { } body && plan.Highlights.Passage(body) is { } passage)
                passages[source.Id] = new(null, null, passage.Spans);
        return passages;
    }

    /// <summary>For each document the page with most groups of the query, then the densest and the first one.</summary>
    static IQueryable<MatchingPage> MatchingPages(KennyDb db, SearchPlan plan, Guid[] ids)
    {
        var lookups = plan.TextProbes.Where(probe => probe.Group != SearchPlan.ExcludedGroup)
            .GroupBy(probe => probe.Group, probe => $"({probe.Query})").ToArray();
        var groups = lookups.Select(lookup => lookup.Key).ToArray();
        var queries = lookups.Select(lookup => string.Join(" | ", lookup)).ToArray();
        return db.Database.SqlQuery<MatchingPage>($"""
            WITH probes AS MATERIALIZED (
                SELECT grp, query::tsquery AS query FROM unnest({groups}, {queries}) AS p(grp, query)
            ), pages AS MATERIALIZED (
                SELECT g.document_id, g.id, g.number, t.engine, count(*) AS matched, sum(ts_rank(t.search, p.query, 1)) AS density
                FROM document_pages AS g JOIN document_page_texts AS t ON t.page_id = g.id JOIN probes AS p ON t.search @@ p.query
                WHERE g.document_id = ANY({ids})
                GROUP BY g.document_id, g.id, g.number, t.engine
            ), best AS (
                SELECT DISTINCT ON (document_id) document_id, id, number, engine
                FROM pages ORDER BY document_id, matched DESC, density DESC, number, engine COLLATE "C"
            )
            SELECT b.document_id, b.id AS page_id, b.number AS page_number, t.text AS body,
                (SELECT count(DISTINCT p.id)::integer FROM pages AS p WHERE p.document_id = b.document_id) AS pages
            FROM best AS b JOIN document_page_texts AS t ON t.page_id = b.id AND t.engine = b.engine
            """);
    }

    static int CandidatePool(DocumentSearchRequest request)
    {
        var needed = (long)request.Offset + request.Limit;
        return (int)Math.Min(Math.Max(MinimumCandidatePool, needed), int.MaxValue / SourcesPerDocument);
    }

    static string Excerpt(string body)
    {
        const int length = 400;
        var text = body.ReplaceLineEndings(" ").Trim();
        if (text.Length <= length)
            return text;
        var end = text.LastIndexOf(' ', length);
        return text[..(end > length / 2 ? end : length)] + "…";
    }

    [GeneratedRegex(@"\A[A-Z]{3}\z")]
    private static partial Regex CurrencyCode();

    internal sealed class RankedMatch
    {
        public Guid DocumentId { get; init; }
        public int Groups { get; init; }
        public double Score { get; init; }
    }

    internal sealed class MatchingPage
    {
        public Guid DocumentId { get; init; }
        public Guid PageId { get; init; }
        public int PageNumber { get; init; }
        public required string Body { get; init; }
        public int Pages { get; init; }
    }

    internal sealed class SourceText
    {
        public Guid Id { get; init; }
        public string? Body { get; init; }
    }

    sealed record ClassicResult(List<Candidate> Candidates, SearchPlan Plan, DocumentSearchPrecision Precision);

    sealed class Candidate
    {
        public Guid DocumentId { get; init; }
        public required string Title { get; init; }
        public DateOnly? DocumentDate { get; init; }
        public string? Correspondent { get; init; }

        /// <summary>The groups of the query found by the words themselves; none for a purely semantic match.</summary>
        public int Groups { get; init; }
        public double Score { get; set; }
        public bool Close { get; set; }

        /// <summary>The semantic passage, for results without matching words.</summary>
        public DocumentSearchHit.Passage? Excerpt { get; set; }
    }
}
