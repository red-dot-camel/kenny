using Kenny.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Documents;

/// <summary>
/// Resolves typed words in the word list of the archive. It knows every person's words, so nothing from it may be shown;
/// a variant has an effect only through a document the caller can see.
/// </summary>
internal static class SearchVocabulary
{
    // More than a household archive has for one word; only a fragment inside very many words reaches it.
    const int MaximumVariants = 400;
    const int MaximumCorrections = 5;
    const int MaximumSuggestions = 60;
    const int ShortestCorrected = 4;
    const int ShortestPart = 3;

    // From this length on, two errors still leave the word recognizable.
    const int LongWord = 8;

    /// <summary>
    /// Inflections of each folded word and compounds that contain it; those that begin with it need no list. The typed form, if any, decides whether it is a filler word.
    /// </summary>
    public static async Task<Dictionary<string, SearchVariants>> ExpandAsync(
        KennyDb db, IReadOnlyCollection<(string Word, string Typed)> words, CancellationToken cancellationToken)
    {
        var distinct = words.DistinctBy(w => w.Word).ToArray();
        if (distinct.Length == 0)
            return [];
        var folded = distinct.Select(w => w.Word).ToArray();
        var typed = distinct.Select(w => w.Typed.ToLowerInvariant()).ToArray();
        // The words hold only letters, so they need no escaping in LIKE. A short stem would match too much inside other
        // words (Müller, Müll).
        var rows = await db.Database.SqlQuery<Row>($"""
            WITH typed AS MATERIALIZED (
                SELECT word, ts_lexize('pg_catalog.german_stem', word) AS german, ts_lexize('pg_catalog.english_stem', word) AS english,
                    spelled <> '' AND (coalesce(cardinality(ts_lexize('pg_catalog.german_stem', spelled)) = 0, false)
                        OR coalesce(cardinality(ts_lexize('pg_catalog.english_stem', spelled)) = 0, false)) AS filler
                FROM unnest({folded}, {typed}) AS t(word, spelled)
            )
            SELECT t.word AS typed, t.filler, v.word AS variant, coalesce(v.inflection, false) AS inflection
            FROM typed AS t LEFT JOIN LATERAL (
                SELECT found.word, bool_or(found.inflection) AS inflection
                FROM (
                    SELECT w.word, true AS inflection FROM search_words AS w WHERE w.german = t.german[1]
                    UNION ALL
                    SELECT w.word, true FROM search_words AS w WHERE w.english = t.english[1]
                    UNION ALL
                    SELECT w.word, false FROM search_words AS w
                    WHERE char_length(t.word) >= 4 AND w.word LIKE '%' || t.word || '%'
                    UNION ALL
                    SELECT w.word, false FROM search_words AS w
                    WHERE char_length(t.word) = 3 AND w.word LIKE '%' || t.word
                    UNION ALL
                    SELECT w.word, false FROM search_words AS w
                    WHERE char_length(t.german[1]) >= 5 AND w.german LIKE '%' || t.german[1] || '%'
                ) AS found
                WHERE found.word <> t.word AND (found.inflection OR NOT starts_with(found.word, t.word))
                GROUP BY found.word
                ORDER BY bool_or(found.inflection) DESC, found.word LIKE '%' || t.word DESC, char_length(found.word), found.word
                LIMIT {MaximumVariants}
            ) AS v ON NOT t.filler
            """).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.GroupBy(row => row.Typed, StringComparer.Ordinal).ToDictionary(group => group.Key, group =>
        {
            var word = group.Key;
            var compounds = group.Where(row => !row.Inflection).Select(row => row.Variant).OfType<string>().ToArray();
            var kinds = compounds.Where(v => v.EndsWith(word, StringComparison.Ordinal)).ToArray();
            return new SearchVariants(word)
            {
                IsFiller = group.First().Filler,
                Inflections = [.. group.Where(row => row.Inflection).Select(row => row.Variant).OfType<string>()],
                Kinds = kinds,
                Others = [.. compounds.Except(kinds)],
            };
        }, StringComparer.Ordinal);
    }

    /// <summary>The words with the fewest typing errors, for each word that has any similar one.</summary>
    public static async Task<Dictionary<string, string[]>> CorrectAsync(
        KennyDb db, IReadOnlyCollection<string> words, CancellationToken cancellationToken)
    {
        var folded = words.Where(word => word.Length >= ShortestCorrected).Distinct().ToArray();
        if (folded.Length == 0)
            return [];
        // The trigram index proposes candidates; the number of typing errors decides. A long word may also stand inside a
        // compound: Schornsteinfeger in Bezirksschornsteinfeger.
        var rows = await db.Database.SqlQuery<Suggestion>($"""
            SELECT t.word AS typed, v.word AS variant
            FROM unnest({folded}) AS t(word) CROSS JOIN LATERAL (
                (SELECT w.word FROM search_words AS w
                WHERE w.word % t.word AND w.word <> t.word
                GROUP BY w.word ORDER BY similarity(w.word, t.word) DESC, w.word LIMIT {MaximumSuggestions})
                UNION
                (SELECT w.word FROM search_words AS w
                WHERE char_length(t.word) >= {LongWord} AND t.word <% w.word
                GROUP BY w.word ORDER BY word_similarity(t.word, w.word) DESC, w.word LIMIT {MaximumSuggestions})
            ) AS v
            """).ToListAsync(cancellationToken).ConfigureAwait(false);
        var corrections = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var group in rows.GroupBy(row => row.Typed, StringComparer.Ordinal))
        {
            var word = group.Key;
            var isLong = word.Length >= LongWord;
            var similar = group.Select(row => (Word: row.Variant, Errors: TypingErrors(word, row.Variant)))
                .Where(v => v.Errors > 0 && (word.Length > 5 || v.Word[0] == word[0])).ToArray();
            if (isLong)
                similar = [.. similar, .. group.Select(row => ClosestPart(word, row.Variant)).Where(v => v.Errors > 0)];
            var close = similar.Where(v => v.Errors <= (isLong ? 2 : 1)).ToArray();
            if (close.Length > 0)
                corrections[word] = [.. close.Where(v => v.Errors == close.Min(c => c.Errors)).Select(v => v.Word)
                    .Distinct().Order(StringComparer.Ordinal).Take(MaximumCorrections)];
        }
        return corrections;
    }

    /// <summary>
    /// Divides compounds that the archive does not know into two words that it does: Brillenrechnung into Brillen and
    /// Rechnung. The most even division wins. A part is known as a word, in the form that joins it to another, or from
    /// other compounds such as Gleitsichtbrille.
    /// </summary>
    public static async Task<Dictionary<string, (string First, string Second)>> DivideAsync(
        KennyDb db, IReadOnlyCollection<string> words, CancellationToken cancellationToken)
    {
        var divisions = words.Distinct().SelectMany(word => Enumerable.Range(ShortestPart, Math.Max(0, word.Length - ShortestPart - ShortestCorrected + 1))
            .Select(length => (Word: word, First: word[..length], Second: word[length..]))).ToArray();
        if (divisions.Length == 0)
            return [];
        // The undivided word does not count: it says nothing about its parts, and only another person may have it.
        var parts = divisions.SelectMany(d => new[] { (Part: d.First, d.Word), (Part: d.Second, d.Word) }).Distinct().ToArray();
        var (part, whole) = (parts.Select(p => p.Part).ToArray(), parts.Select(p => p.Word).ToArray());
        var known = (await db.Database.SqlQuery<string>($"""
            WITH parts AS MATERIALIZED (
                SELECT part, whole, (ts_lexize('pg_catalog.german_stem', part))[1] AS stem FROM unnest({part}, {whole}) AS p(part, whole)
            )
            SELECT p.part AS "Value" FROM parts AS p JOIN search_words AS w ON w.word = p.part
            UNION
            SELECT p.part FROM parts AS p JOIN search_words AS w ON w.german = p.stem
            UNION
            SELECT p.part FROM parts AS p JOIN search_words AS w ON w.word LIKE p.part || '%' AND w.word <> p.whole WHERE char_length(p.part) >= 4
            UNION
            SELECT p.part FROM parts AS p JOIN search_words AS w ON w.word LIKE '%' || p.part AND w.word <> p.whole WHERE char_length(p.part) >= 4
            UNION
            SELECT p.part FROM parts AS p JOIN search_words AS w ON w.german LIKE '%' || p.stem AND w.word <> p.whole WHERE char_length(p.stem) >= 5
            """).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        return divisions.Where(d => known.Contains(d.First) && known.Contains(d.Second))
            .GroupBy(d => d.Word, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.MaxBy(d => Math.Min(d.First.Length, d.Second.Length)) is var best
                ? (best.First, best.Second) : default, StringComparer.Ordinal);
    }

    /// <summary>The part of a longer word that needs the fewest corrections, one letter longer or shorter at most.</summary>
    static (string Word, int Errors) ClosestPart(string word, string longer)
    {
        var best = (Word: longer, Errors: int.MaxValue);
        for (var length = word.Length - 1; length <= word.Length + 1; length++)
            for (var start = 0; start + length <= longer.Length; start++)
            {
                var errors = TypingErrors(word, longer.Substring(start, length));
                if (errors < best.Errors)
                    best = (longer.Substring(start, length), errors);
            }
        return best;
    }

    /// <summary>Wrong, missing, extra and swapped neighbouring letters between two words.</summary>
    internal static int TypingErrors(string left, string right)
    {
        var beforeLast = new int[right.Length + 1];
        var last = Enumerable.Range(0, right.Length + 1).ToArray();
        for (var i = 1; i <= left.Length; i++)
        {
            var current = new int[right.Length + 1];
            current[0] = i;
            for (var j = 1; j <= right.Length; j++)
            {
                current[j] = Math.Min(Math.Min(current[j - 1], last[j]) + 1, last[j - 1] + (left[i - 1] == right[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && left[i - 1] == right[j - 2] && left[i - 2] == right[j - 1])
                    current[j] = Math.Min(current[j], beforeLast[j - 2] + 1);
            }
            (beforeLast, last) = (last, current);
        }
        return last[^1];
    }

    internal sealed class Row
    {
        public required string Typed { get; init; }
        public bool Filler { get; init; }
        public string? Variant { get; init; }
        public bool Inflection { get; init; }
    }

    internal sealed class Suggestion
    {
        public required string Typed { get; init; }
        public required string Variant { get; init; }
    }
}
