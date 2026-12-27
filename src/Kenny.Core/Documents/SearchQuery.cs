using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Kenny.Core.Documents;

/// <summary>
/// What a person typed: every group must match, one of its terms is enough, and no excluded term may occur. Reads any
/// input; quotes, <c>-word</c> and <c>OR</c>/<c>oder</c> are optional, and signs inside numbers and names are not operators.
/// </summary>
internal sealed partial record SearchQuery(IReadOnlyList<IReadOnlyList<SearchTerm>> Groups, IReadOnlyList<SearchTerm> Excluded)
{
    /// <summary>Bounds the work of one search; far above what people type.</summary>
    public const int MaximumGroups = 24;

    static readonly Dictionary<string, int> s_months = Months();

    public static SearchQuery Parse(string text)
    {
        // A lone surrogate is not text; PostgreSQL would refuse it.
        text = Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text));
        var groups = new List<List<SearchTerm>>();
        var excluded = new List<SearchTerm>();
        var alternative = false;
        var afterNumber = false;
        foreach (Match match in Part().Matches(text))
        {
            var part = match.Value;
            if (Alternative().IsMatch(part))
            {
                alternative = groups.Count > 0;
                continue;
            }
            // "149,99 €" and "649 Euro": the currency adds nothing to the number.
            if (afterNumber && Currency().IsMatch(part))
                continue;
            var exclude = Exclusion().IsMatch(part);
            if (Read(exclude ? part[1..] : part) is not { } term)
                continue;
            afterNumber = term.Kind is SearchTermKind.Amount or SearchTermKind.Identifier;
            if (exclude)
                excluded.Add(term);
            else if (alternative)
                groups[^1].Add(term);
            else
                groups.Add([term]);
            alternative = false;
        }
        if (groups.Count == 0)
        {
            groups = excluded.ConvertAll(term => new List<SearchTerm> { term });
            excluded.Clear();
        }
        return new([.. groups.Take(MaximumGroups)], [.. excluded.Take(MaximumGroups)]);
    }

    /// <summary>The folded words that may vary, each with its typed form when it stands alone.</summary>
    public (string Word, string Typed)[] VaryingWords() =>
        [.. Groups.SelectMany(group => group).Concat(Excluded).Where(term => term.MayVary)
            .SelectMany(term => term.Words.Select(word => (word, term.Kind == SearchTermKind.Word ? term.Typed : "")))];

    /// <summary>Without words like "the" or "und", unless nothing else was typed.</summary>
    public SearchQuery WithoutFillers(IReadOnlyDictionary<string, SearchVariants> variants)
    {
        var groups = Groups.Where(group => !group.All(term => term.Kind == SearchTermKind.Word && variants[term.Joined].IsFiller)).ToArray();
        return groups.Length == 0 ? this : this with { Groups = groups };
    }

    /// <summary>With compounds replaced by the two words they consist of.</summary>
    public SearchQuery WithDivided(IReadOnlyDictionary<string, (string First, string Second)> divisions) => this with
    {
        Groups = [.. Groups.SelectMany(group =>
            group is [{ Kind: SearchTermKind.Word } term] && divisions.TryGetValue(term.Joined, out var parts)
                ? new IReadOnlyList<SearchTerm>[] { [Part(parts.First)], [Part(parts.Second)] }
                : [group]).Take(MaximumGroups)],
    };

    static SearchTerm Part(string word) => new(SearchTermKind.Word, word, [word]);

    static SearchTerm? Read(string part)
    {
        var words = SearchText.Tokens(part).ConvertAll(token => token.Word);
        if (words.Count == 0)
            return null;
        if (Quoted().IsMatch(part))
            return new(SearchTermKind.Phrase, part, words);
        var typed = part.Trim('.', ',', ';', ':', '!', '?', '(', ')', '€');
        if (ReadDate(typed) is { } date)
            return new(SearchTermKind.Date, typed, words) { Days = (date, date) };
        if (ReadAmount(typed) is { } amount)
            return new(SearchTermKind.Amount, typed, words) { Amount = amount };
        if (words is [{ Length: 4 } number] && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year is >= 1900 and < 2100)
            return new(SearchTermKind.Year, typed, words) { Days = (new(year, 1, 1), new(year, 12, 31)) };
        if (words.Any(word => char.IsAsciiDigit(word[0])))
            return new(SearchTermKind.Identifier, typed, words);
        if (words is [var name] && s_months.TryGetValue(name, out var month))
            return new(SearchTermKind.Month, typed, words) { Month = month };
        return new(words.Count == 1 ? SearchTermKind.Word : SearchTermKind.Hyphenated, typed, words);
    }

    static DateOnly? ReadDate(string part) =>
        DateOnly.TryParseExact(part, ["d.M.yyyy", "d.M.yy", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    static decimal? ReadAmount(string part)
    {
        var separator = GermanAmount().IsMatch(part) ? '.' : EnglishAmount().IsMatch(part) ? ',' : '\0';
        if (separator == '\0')
            return null;
        var plain = part.Replace(separator.ToString(), "", StringComparison.Ordinal).Replace(',', '.').TrimStart('-', '+');
        return decimal.TryParse(plain, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ? amount : null;
    }

    static Dictionary<string, int> Months()
    {
        var months = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var names in new[] { MonthNames("de"), MonthNames("en") })
            for (var month = 1; month <= 12; month++)
                months[SearchText.Fold(names[month - 1])] = month;
        return months;
    }

    /// <summary>Full month names in German or English.</summary>
    public static string[] MonthNames(string language) => CultureInfo.GetCultureInfo(language).DateTimeFormat.MonthNames;

    // An IBAN in groups of four is one term; so is everything between quotation marks.
    [GeneratedRegex("""\b[A-Za-z]{2}\d{2}(?: (?=[A-Za-z]*\d)[0-9A-Za-z]{4}){3,7}(?: [0-9A-Za-z]{1,3})?\b|-?["„“”«»][^"„“”«»]+["„“”«»]|\S+""")]
    private static partial Regex Part();

    [GeneratedRegex("""\A["„“”«»].+["„“”«»]\z""", RegexOptions.Singleline)]
    private static partial Regex Quoted();

    [GeneratedRegex("""\A-[\p{L}"„“”«»]""")]
    private static partial Regex Exclusion();

    [GeneratedRegex(@"\A(?:or|oder|\|)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Alternative();

    [GeneratedRegex(@"\A(?:€|eur|euro)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Currency();

    [GeneratedRegex(@"\A[-+]?(?:\d{1,3}(?:\.\d{3})+(?:,\d{2})?|\d{1,12},\d{2})-?\z")]
    private static partial Regex GermanAmount();

    [GeneratedRegex(@"\A[-+]?(?:\d{1,3}(?:,\d{3})+\.\d{2}|\d{1,12}\.\d{2})\z")]
    private static partial Regex EnglishAmount();
}
