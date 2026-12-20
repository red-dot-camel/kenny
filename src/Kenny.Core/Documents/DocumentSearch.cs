using System.Text.RegularExpressions;
using Kenny.Core.Access;
using Kenny.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Documents;

/// <summary>Queries the archive without depending on OCR providers, jobs, AI or embeddings.</summary>
public sealed partial class DocumentSearch(IDbContextFactory<KennyDb> databases)
{
    /// <summary>Returns a bounded page of results for the authenticated session, not a caller-supplied account.</summary>
    public async Task<IReadOnlyList<DocumentSearchHit>> SearchAsync(
        DocumentSearchRequest request, SignedInUser? caller, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (caller is null)
            return [];

        var text = request.Text?.Trim() ?? "";
        Validate(request, text);
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var documents = Filter(DocumentReader.VisibleTo(db, caller), request);

        IQueryable<Candidate> candidates = text.Length == 0
            ? documents.Select(d => new Candidate
            {
                DocumentId = d.Id,
                Title = d.Title,
                DocumentDate = d.DocumentDate,
                Body = null,
                Mode = null,
            })
            : from d in documents
              join match in Matches(db, text) on d.Id equals match.DocumentId
              select new Candidate
              {
                  DocumentId = d.Id,
                  Title = d.Title,
                  DocumentDate = d.DocumentDate,
                  Score = match.Score,
                  PageId = match.PageId,
                  PageNumber = match.PageNumber,
                  Body = match.Body,
                  Mode = match.Mode,
              };

        var sorted = request.Sort switch
        {
            DocumentSearchSort.Relevance when text.Length == 0 => candidates.OrderBy(c => c.DocumentId),
            DocumentSearchSort.Relevance => candidates.OrderByDescending(c => c.Score).ThenBy(c => c.DocumentId),
            DocumentSearchSort.Newest => candidates.OrderBy(c => c.DocumentDate == null).ThenByDescending(c => c.DocumentDate)
                .ThenBy(c => c.DocumentId),
            DocumentSearchSort.Oldest => candidates.OrderBy(c => c.DocumentDate == null).ThenBy(c => c.DocumentDate)
                .ThenBy(c => c.DocumentId),
            DocumentSearchSort.Title => candidates.OrderBy(c => c.Title).ThenBy(c => c.DocumentId),
            _ => throw new ArgumentOutOfRangeException(nameof(request)),
        };

        var page = await sorted.Skip(request.Offset).Take(request.Limit)
            .Select(c => new
            {
                c.DocumentId,
                c.Title,
                c.DocumentDate,
                c.PageId,
                c.PageNumber,
                Headline = c.Body != null && c.Mode != null ? DocumentSearchModel.Passage(c.Body, text, c.Mode) : null,
            }).ToListAsync(cancellationToken);
        return page.Select(c => new DocumentSearchHit(c.DocumentId, c.Title, c.DocumentDate,
            c.Headline is null ? null : new(c.PageId, c.PageNumber, ParseSpans(c.Headline)))).ToArray();
    }

    static IQueryable<Document> Filter(IQueryable<Document> documents, DocumentSearchRequest request)
    {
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
            // Round the bounds, not the indexed column. This preserves bigint precision and fractional bounds.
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
        if (text.Length > 256 || text.AsSpan().ContainsAny('\0', '\u0001', '\u0002') ||
            request.Limit is < 1 or > 100 || request.Offset < 0 ||
            request.FromDate > request.ThroughDate || !Enum.IsDefined(request.Sort) ||
            request.NumericRanges.Any(r => r.FieldId <= 0 || r.Minimum > r.Maximum ||
                (r.Currency is not null && !CurrencyCode().IsMatch(r.Currency))))
            throw new ArgumentException("Invalid archive search criteria.", nameof(request));
    }

    internal static IQueryable<RankedMatch> Matches(KennyDb db, string text)
    {
        var pattern = HasTrigram().IsMatch(text)
            ? "%" + text.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%"
            : null;
        var fuzzy = FuzzyWord().IsMatch(text);
        // The predicate stays on the indexed columns. Ranking and passage selection only follow candidate matching.
        return db.Database.SqlQuery<RankedMatch>($"""
            WITH terms AS (
                SELECT {text}::text AS term, {pattern}::text AS pattern, {fuzzy} AS fuzzy,
                    plainto_tsquery('pg_catalog.german', {text}) AS de,
                    plainto_tsquery('pg_catalog.english', {text}) AS en
            ), sources AS (
                SELECT id AS document_id, NULL::uuid AS page_id, NULL::integer AS page_number, ''::text AS engine,
                    search_text AS body, search_german, search_english
                FROM documents
                UNION ALL
                SELECT p.document_id, p.id, p.number, t.engine, t.text, t.search_german, t.search_english
                FROM document_page_texts t JOIN document_pages p ON p.id = t.page_id
            ), matches AS (
                SELECT document_id, page_id, page_number, engine, body,
                    CASE WHEN search_german @@ de THEN ts_rank(search_german, de, 32) ELSE 0 END AS rank_de,
                    CASE WHEN search_english @@ en THEN ts_rank(search_english, en, 32) ELSE 0 END AS rank_en,
                    body ILIKE pattern AS partial,
                    strict_word_similarity(term, body) AS similarity
                FROM sources CROSS JOIN terms
                WHERE search_german @@ de OR search_english @@ en OR body ILIKE pattern OR (fuzzy AND body %>> term)
            )
            SELECT DISTINCT ON (document_id)
                document_id, page_id, page_number, body,
                CASE WHEN rank_de > 0 AND rank_de >= rank_en THEN 'german' WHEN rank_en > 0 THEN 'english'
                     WHEN partial THEN 'partial' ELSE 'fuzzy' END AS mode,
                CASE WHEN rank_de > 0 OR rank_en > 0 THEN 2 + greatest(rank_de, rank_en)
                     WHEN partial THEN 1 ELSE similarity END AS score
            FROM matches
            ORDER BY document_id, score DESC, page_number NULLS FIRST, engine COLLATE "C", page_id
            """);
    }

    static List<DocumentSearchHit.Span> ParseSpans(string headline)
    {
        var spans = new List<DocumentSearchHit.Span>();
        var highlighted = false;
        var start = 0;
        for (var i = 0; i < headline.Length; i++)
        {
            if (headline[i] is not ('\u0001' or '\u0002'))
                continue;
            if (i > start)
                spans.Add(new(headline[start..i], highlighted));
            highlighted = headline[i] == '\u0001';
            start = i + 1;
        }
        if (start < headline.Length)
            spans.Add(new(headline[start..], highlighted));
        return spans;
    }

    [GeneratedRegex(@"[\p{L}\p{Nd}]{3}")]
    private static partial Regex HasTrigram();

    [GeneratedRegex(@"\A[\p{L}\p{Nd}]{4,}\z")]
    private static partial Regex FuzzyWord();

    [GeneratedRegex(@"\A[A-Z]{3}\z")]
    private static partial Regex CurrencyCode();

    internal sealed class RankedMatch
    {
        public Guid DocumentId { get; set; }
        public Guid? PageId { get; set; }
        public int? PageNumber { get; set; }
        public required string Body { get; set; }
        public required string Mode { get; set; }
        public float Score { get; set; }
    }

    sealed class Candidate
    {
        public Guid DocumentId { get; init; }
        public required string Title { get; init; }
        public DateOnly? DocumentDate { get; init; }
        public Guid? PageId { get; init; }
        public int? PageNumber { get; init; }
        public string? Body { get; init; }
        public string? Mode { get; init; }
        public float Score { get; init; }
    }
}
