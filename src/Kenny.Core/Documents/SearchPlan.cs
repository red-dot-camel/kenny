using System.Globalization;

namespace Kenny.Core.Documents;

/// <summary>The index lookups for a query, and what to highlight in a matching text.</summary>
internal sealed class SearchPlan
{
    /// <summary>The bit of excluded terms, above those of the groups.</summary>
    public const int ExcludedGroup = SearchQuery.MaximumGroups + 1;

    const int IdentifierScore = 100;
    const int PhraseScore = 5;

    // PostgreSQL compares every page it finds with all alternatives, so a few short lookups are much faster than a long one.
    const int WordsPerLookup = 12;

    // Shorter numbers must also agree in where they are divided: 1-2345 is not 12-345.
    const int DistinctiveLength = 8;

    readonly IReadOnlyDictionary<string, SearchVariants> _variants;
    readonly IReadOnlyDictionary<string, SearchVariants[]> _corrections;
    readonly List<SearchProbe> _probes = [];
    readonly List<SearchProbe> _textProbes = [];

    /// <param name="query">What the person typed, without filler words.</param>
    /// <param name="variants">The variants of the words that may vary.</param>
    /// <param name="corrections">Similar words with their own variants; empty when only direct matches count.</param>
    public SearchPlan(
        SearchQuery query, IReadOnlyDictionary<string, SearchVariants> variants, IReadOnlyDictionary<string, SearchVariants[]> corrections)
    {
        _variants = variants;
        _corrections = corrections;
        for (var group = 0; group < query.Groups.Count; group++)
        {
            All |= 1 << group;
            if (query.Groups[group].Any(term => term.IsEssential))
                Essential |= 1 << group;
            if (query.Groups[group].Any(term => term.Kind is not (SearchTermKind.Year or SearchTermKind.Month)))
                Subjects |= 1 << group;
            foreach (var term in query.Groups[group])
                Add(group, term);
        }
        foreach (var term in query.Excluded)
            Exclude(term);
    }

    /// <summary>Lookups in the metadata, one for each way in which a word can match.</summary>
    public IReadOnlyList<SearchProbe> Probes => _probes;

    /// <summary>
    /// Lookups in the text of the pages. The text counts so little that finer distinctions would not change the order,
    /// while each lookup of a common word visits most pages.
    /// </summary>
    public IReadOnlyList<SearchProbe> TextProbes => _textProbes;

    public SearchHighlights Highlights { get; } = new();

    /// <summary>Terms with a day, month or amount that a document can also carry in its metadata.</summary>
    public List<(int Group, SearchTerm Term)> Values { get; } = [];

    /// <summary>All groups of the query as bits.</summary>
    public int All { get; }

    /// <summary>Groups that a close match must also contain.</summary>
    public int Essential { get; }

    /// <summary>Groups that say what a document is about; a year or month alone does not.</summary>
    public int Subjects { get; }

    void Add(int group, SearchTerm term)
    {
        switch (term.Kind)
        {
            case SearchTermKind.Word:
                AddWord(group, term);
                break;
            case SearchTermKind.Hyphenated:
                var parts = term.Words.Select(WordForms).ToArray();
                Probe(group, 1, [Phrase(parts), Lexeme(term.Joined), Marker(term.Joined)]);
                Probe(group, 0.5, [string.Join(" & ", parts.Select(Any))]);
                Highlights.AddJoined(group, term.Joined);
                Highlights.AddWhole(group, parts.SelectMany(part => part));
                break;
            case SearchTermKind.Phrase:
                Probe(group, 1, [Phrase(term.Words)], PhraseScore);
                Highlights.AddJoined(group, term.Joined);
                break;
            case SearchTermKind.Identifier:
                Probe(group, 0.1, Identifier(term), IdentifierScore);
                Highlights.AddJoined(group, term.Joined);
                break;
            case SearchTermKind.Amount:
                Probe(group, 0.1, Amounts(term).Select(words => Phrase(words)), IdentifierScore);
                Highlights.AddJoined(group, term.Joined);
                Values.Add((group, term));
                break;
            case SearchTermKind.Date when term.Days is { } days:
                foreach (var date in Dates(days.From))
                {
                    Probe(group, 1, [Phrase(date)]);
                    Highlights.AddJoined(group, string.Concat(date));
                }
                Values.Add((group, term));
                break;
            default:
                Probe(group, 1, [Lexeme(term.Joined)]);
                Highlights.AddWhole(group, [term.Joined]);
                Values.Add((group, term));
                break;
        }
    }

    void AddWord(int group, SearchTerm term)
    {
        var word = _variants[term.Joined];
        string[] itself = [Lexeme(term.Joined), Marker(term.Joined)];
        Add(_probes, group, 1, itself);
        Add(_probes, group, 0.9, word.Inflections.Select(Lexeme));
        Add(_textProbes, group, 1, [.. itself, .. word.Inflections.Select(Lexeme)]);
        Compounds(group, word, 0.7, 0.6, 0.35);
        Highlights.AddJoined(group, term.Joined);
        Highlights.AddWhole(group, word.Inflections);
        Highlights.AddPart(group, term.Typed, word.Compounds);
        foreach (var correction in _corrections.GetValueOrDefault(term.Joined) ?? [])
        {
            Probe(group, 0.35, [Lexeme(correction.Word), .. correction.Inflections.Select(Lexeme)]);
            Compounds(group, correction, 0.25, 0.2, 0.1);
            Highlights.AddWhole(group, [correction.Word, .. correction.Inflections]);
            Highlights.AddPart(group, correction.Word, correction.Compounds);
        }
    }

    void Compounds(int group, SearchVariants word, double kinds, double beginnings, double others)
    {
        if (word.Beginning is { } beginning)
        {
            Probe(group, beginnings, [Lexeme(beginning) + ":*"]);
            Highlights.AddBeginning(group, beginning);
        }
        foreach (var (factor, words) in new[] { (kinds, word.Kinds), (others, word.Others) })
            foreach (var some in words.Select(Lexeme).Chunk(WordsPerLookup))
                Add(_probes, group, factor, some);
        foreach (var some in word.Compounds.Select(Lexeme).Chunk(WordsPerLookup))
            Add(_textProbes, group, beginnings, some);
    }

    void Exclude(SearchTerm term) => Probe(ExcludedGroup, 0, term.Kind switch
    {
        SearchTermKind.Word => [Lexeme(term.Joined), .. _variants[term.Joined].Inflections.Select(Lexeme)],
        SearchTermKind.Hyphenated => [Phrase(term.Words), Lexeme(term.Joined), Marker(term.Joined)],
        SearchTermKind.Identifier => Identifier(term),
        _ => [Phrase(term.Words)],
    });

    void Probe(int group, double factor, IEnumerable<string> alternatives, double fixedScore = 0)
    {
        string[] queries = [.. alternatives];
        Add(_probes, group, factor, queries, fixedScore);
        Add(_textProbes, group, factor, queries, fixedScore);
    }

    static void Add(List<SearchProbe> probes, int group, double factor, IEnumerable<string> alternatives, double fixedScore = 0)
    {
        var query = string.Join(" | ", alternatives.Select(alternative => $"({alternative})"));
        if (query.Length > 0)
            probes.Add(new(group, factor, fixedScore, query));
    }

    string[] WordForms(string word) =>
        [word, .. _variants.GetValueOrDefault(word)?.Inflections ?? [], .. (_corrections.GetValueOrDefault(word) ?? []).Select(c => c.Word)];

    static IEnumerable<string> Identifier(SearchTerm term)
    {
        yield return Phrase(term.Words);
        var undivided = term.Typed.All(char.IsLetterOrDigit);
        if (undivided || term.Joined.Length >= DistinctiveLength)
            yield return Marker(term.Joined);
        if (!undivided && term.Joined.All(char.IsAsciiDigit))
            yield return Lexeme(term.Joined);
    }

    /// <summary>1.249,95 and 1249,95: the spellings differ only in where the digits are divided.</summary>
    static IEnumerable<string[]> Amounts(SearchTerm term)
    {
        var digits = term.Joined;
        if (term.Words[^1].Length == 3)
            return [[.. term.Words], [digits]];
        var (whole, cents) = (digits[..^2], digits[^2..]);
        var first = whole.Length % 3;
        string[] thousands = [.. first > 0 ? new[] { whole[..first] } : [], .. whole[first..].Chunk(3).Select(part => new string(part)), cents];
        return whole.Length > 3 ? [[whole, cents], thousands] : [[whole, cents]];
    }

    static IEnumerable<string[]> Dates(DateOnly date)
    {
        string Part(string format) => date.ToString(format, CultureInfo.InvariantCulture);
        var english = SearchText.Fold(SearchQuery.MonthNames("en")[date.Month - 1]);
        string[] months = [.. new[] { Part("%M"), Part("MM"), english, SearchText.Fold(SearchQuery.MonthNames("de")[date.Month - 1]) }.Distinct()];
        foreach (var day in new[] { Part("%d"), Part("dd") }.Distinct())
        {
            foreach (var month in months)
            {
                yield return [day, month, Part("yyyy")];
                yield return [day, month, Part("yy")];
            }
            yield return [english, day, Part("yyyy")];
        }
        yield return [Part("yyyy"), Part("MM"), Part("dd")];
    }

    static string Any(IEnumerable<string> words) => $"({string.Join(" | ", words.Select(Lexeme))})";

    static string Phrase(IEnumerable<string[]> parts) => string.Join(" <-> ", parts.Select(Any));

    static string Phrase(IEnumerable<string> words) => string.Join(" <-> ", words.Select(Lexeme));

    static string Marker(string joined) => Lexeme("=" + joined);

    // Folded words hold only letters or digits; the quoting makes that independent of the syntax of tsquery.
    static string Lexeme(string word) =>
        $"'{word.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "''", StringComparison.Ordinal)}'";
}
