using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Kenny.Core.Help;

/// <summary>A help file before parsing: its language, file name without extension and complete text.</summary>
public sealed record HelpSource(string Language, string Name, string Text);

/// <summary>
/// The help topics shipped with Kenny as Markdown files in <c>Help/Content/{language}</c>, embedded in this assembly, so
/// help works offline and never reads user data. Each file starts with a front matter block of <c>key: value</c> lines.
/// The English files define <c>id</c>, <c>title</c>, <c>category</c>, <c>order</c>, <c>summary</c> and optionally
/// <c>keywords</c>, <c>related</c> and <c>pages</c> (comma-separated lists); translations only repeat <c>id</c>,
/// <c>title</c> and <c>summary</c> and may add <c>keywords</c>. <see cref="Problems"/> lists everything a content check
/// should reject; a topic with a problem is left out rather than shown half-valid.
/// </summary>
public sealed partial class HelpCatalog
{
    public const string English = "en";
    public const string German = "de";
    public const string DefaultTopicId = "getting-started";

    static readonly string[] Languages = [English, German];
    static readonly string[] TranslationKeys = ["id", "title", "summary", "keywords"];
    static readonly string[] AllKeys = ["id", "title", "summary", "keywords", "category", "order", "related", "pages"];

    static readonly Lazy<HelpCatalog> Shipped = new(() => Load(typeof(HelpCatalog).Assembly));

    readonly Dictionary<string, Dictionary<string, Entry>> _byLanguage;
    readonly List<(string Pattern, string Id)> _pages;

    HelpCatalog(Dictionary<string, Dictionary<string, Entry>> byLanguage, List<(string, string)> pages, List<string> problems)
    {
        _byLanguage = byLanguage;
        _pages = pages;
        Problems = problems;
    }

    /// <summary>The catalog built from the files embedded in this assembly.</summary>
    public static HelpCatalog Default => Shipped.Value;

    /// <summary>Why the content is invalid; empty for valid content.</summary>
    public IReadOnlyList<string> Problems { get; }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex IdPattern();

    public static HelpCatalog Load(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var sources = new List<HelpSource>();
        foreach (var resource in assembly.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            var parts = resource.Replace('\\', '/').Split('/');
            if (parts is not ["help", var language, var file] || !file.EndsWith(".md", StringComparison.Ordinal))
                continue;
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream, Encoding.UTF8);
            sources.Add(new HelpSource(language, file[..^3], reader.ReadToEnd()));
        }

        return FromSources(sources);
    }

    public static HelpCatalog FromSources(IEnumerable<HelpSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var problems = new List<string>();
        var parsed = new Dictionary<string, Dictionary<string, Parsed>>();
        foreach (var language in Languages)
            parsed[language] = [];

        foreach (var source in sources)
        {
            var where = $"{source.Language}/{source.Name}";
            if (!parsed.TryGetValue(source.Language, out var topics))
            {
                problems.Add($"{where}: unsupported language.");
                continue;
            }

            if (Parse(source, where, problems) is not { } topic)
                continue;
            if (!topics.TryAdd(topic.Id, topic))
                problems.Add($"{where}: duplicate topic id '{topic.Id}'.");
        }

        var english = parsed[English];
        foreach (var language in Languages.Where(language => language != English))
        {
            foreach (var id in english.Keys.Except(parsed[language].Keys))
                problems.Add($"{language}/{id}: missing translation.");
            foreach (var id in parsed[language].Keys.Except(english.Keys))
                problems.Add($"{language}/{id}: no English topic of that id.");
        }

        var pages = new List<(string, string)>();
        foreach (var topic in english.Values)
        {
            if (!HelpCategories.All.Contains(topic.Category))
                problems.Add($"en/{topic.Id}: unknown category '{topic.Category}'.");
            foreach (var related in topic.Related.Where(id => id == topic.Id || !english.ContainsKey(id)))
                problems.Add($"en/{topic.Id}: related topic '{related}' does not exist or is the topic itself.");
            foreach (var pattern in topic.Pages)
            {
                if (!HelpPages.IsValidPattern(pattern))
                    problems.Add($"en/{topic.Id}: invalid page pattern '{pattern}'.");
                else if (pages.Find(p => p.Item1 == pattern) is { Item2: { } other })
                    problems.Add($"en/{topic.Id}: page pattern '{pattern}' is already mapped to '{other}'.");
                else
                    pages.Add((pattern, topic.Id));
            }
        }

        foreach (var (language, topics) in parsed)
        {
            foreach (var topic in topics.Values)
            {
                foreach (var target in HelpMarkdown.Targets(topic.Body))
                {
                    if (HelpMarkdown.TopicId(target) is { } id)
                    {
                        if (!english.ContainsKey(id))
                            problems.Add($"{language}/{topic.Id}: link to unknown topic '{id}'.");
                    }
                    else if (!HelpMarkdown.IsAllowedTarget(target))
                    {
                        problems.Add($"{language}/{topic.Id}: link target '{target}' is neither a topic nor a path of Kenny.");
                    }
                }
            }
        }

        if (!english.ContainsKey(DefaultTopicId))
            problems.Add($"en/{DefaultTopicId}: the default topic is missing.");

        var byLanguage = new Dictionary<string, Dictionary<string, Entry>>();
        foreach (var language in Languages)
        {
            var entries = new Dictionary<string, Entry>();
            foreach (var (id, meta) in english)
            {
                var text = parsed[language].GetValueOrDefault(id) ?? meta;
                var topic = new HelpTopic(id, text.Title, meta.Category, meta.Order, text.Summary, text.Body,
                    [.. text.Keywords], meta.Related, meta.Pages);
                entries[id] = new Entry(topic);
            }

            byLanguage[language] = entries;
        }

        return new HelpCatalog(byLanguage, pages, problems);
    }

    /// <summary>The language a culture is shown in: German for any German culture, English otherwise.</summary>
    public static string LanguageOf(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return culture.TwoLetterISOLanguageName == German ? German : English;
    }

    /// <summary>All topics, grouped by category in display order and by <see cref="HelpTopic.Order"/> within a category.</summary>
    public IReadOnlyList<HelpTopic> Topics(CultureInfo culture)
    {
        return [.. Entries(culture).Select(e => e.Topic)
            .OrderBy(t => HelpCategories.All.ToList().IndexOf(t.Category))
            .ThenBy(t => t.Order)
            .ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    public HelpTopic? Find(string id, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(id);
        return _byLanguage[LanguageOf(culture)].TryGetValue(id, out var entry) ? entry.Topic : null;
    }

    /// <summary>The topic that explains <paramref name="path"/>, or null when no topic is mapped to it.</summary>
    public HelpTopic? ForPage(string path, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(path);
        var best = _pages.Select(p => (p.Id, Score: HelpPages.Match(p.Pattern, path))).Where(p => p.Score >= 0)
            .OrderByDescending(p => p.Score).FirstOrDefault();
        return best.Id is null ? null : Find(best.Id, culture);
    }

    /// <summary>
    /// Topics whose title, keywords, summary and text contain every word of <paramref name="query"/>, ignoring case and
    /// diacritics, best matches first. A blank query finds nothing.
    /// </summary>
    public IReadOnlyList<HelpTopic> Search(string query, CultureInfo culture)
    {
        var words = Words(query ?? string.Empty);
        if (words.Count == 0)
            return [];
        var hits = new List<(Entry Entry, int Score)>();
        foreach (var entry in Entries(culture))
        {
            var score = 0;
            foreach (var word in words)
            {
                var found = Weight(entry.Title, word, 10) + Weight(entry.Keywords, word, 6) + Weight(entry.Summary, word, 4) + Weight(entry.Body, word, 1);
                if (found == 0)
                {
                    score = 0;
                    break;
                }

                score += found;
            }

            if (score > 0)
                hits.Add((entry, score));
        }

        return [.. hits.OrderByDescending(h => h.Score).ThenBy(h => h.Entry.Topic.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(h => h.Entry.Topic)];
    }

    Dictionary<string, Entry>.ValueCollection Entries(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return _byLanguage[LanguageOf(culture)].Values;
    }

    static int Weight(string text, string word, int weight)
        => text.Contains(word, StringComparison.Ordinal) ? weight : 0;

    static List<string> Words(string text) => [.. Fold(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 2)];

    static string Fold(string text)
    {
        var decomposed = text.ToLowerInvariant().Replace("ß", "ss", StringComparison.Ordinal).Normalize(NormalizationForm.FormD);
        var folded = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
            folded.Append(char.IsLetterOrDigit(c) ? c : ' ');
        return folded.ToString();
    }

    static Parsed? Parse(HelpSource source, string where, List<string> problems)
    {
        var lines = source.Text.ReplaceLineEndings("\n").Split('\n');
        if (lines.Length < 3 || lines[0].Trim() != "---")
        {
            problems.Add($"{where}: the file must start with a front matter block between '---' lines.");
            return null;
        }

        var close = Array.FindIndex(lines, 1, l => l.Trim() == "---");
        if (close < 0)
        {
            problems.Add($"{where}: the front matter block is not closed with '---'.");
            return null;
        }

        var before = problems.Count;
        var values = new Dictionary<string, string>();
        foreach (var line in lines[1..close].Where(l => l.Trim().Length > 0))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            var key = colon < 0 ? string.Empty : line[..colon].Trim();
            if (!AllKeys.Contains(key))
                problems.Add($"{where}: unknown front matter line '{line.Trim()}'.");
            else if (!values.TryAdd(key, line[(colon + 1)..].Trim()))
                problems.Add($"{where}: front matter key '{key}' is repeated.");
            else if (source.Language != English && !TranslationKeys.Contains(key))
                problems.Add($"{where}: '{key}' is defined in the English file only.");
        }

        string Required(string key)
        {
            if (values.GetValueOrDefault(key) is { Length: > 0 } value)
                return value;
            problems.Add($"{where}: front matter '{key}' is missing.");
            return string.Empty;
        }

        var id = Required("id");
        var title = Required("title");
        var summary = Required("summary");
        var category = source.Language == English ? Required("category") : string.Empty;
        var order = 0;
        if (source.Language == English && !int.TryParse(Required("order"), NumberStyles.None, CultureInfo.InvariantCulture, out order))
            problems.Add($"{where}: 'order' must be a whole number.");
        if (id.Length > 0 && !IdPattern().IsMatch(id))
            problems.Add($"{where}: id '{id}' must use lowercase letters, digits and hyphens.");
        if (id.Length > 0 && id != source.Name)
            problems.Add($"{where}: id '{id}' must equal the file name.");
        var body = string.Join('\n', lines[(close + 1)..]).Trim();
        if (body.Length == 0)
            problems.Add($"{where}: the topic has no text.");

        return problems.Count > before
            ? null
            : new Parsed(id, title, category, order, summary, body, List(values, "keywords"), List(values, "related"), List(values, "pages"));
    }

    static string[] List(Dictionary<string, string> values, string key)
        => values.TryGetValue(key, out var text) ? [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)] : [];

    sealed record Parsed(string Id, string Title, string Category, int Order, string Summary, string Body,
        string[] Keywords, string[] Related, string[] Pages);

    sealed class Entry(HelpTopic topic)
    {
        public HelpTopic Topic { get; } = topic;

        public string Title { get; } = Fold(topic.Title);

        public string Keywords { get; } = Fold(string.Join(' ', topic.Keywords));

        public string Summary { get; } = Fold(topic.Summary);

        public string Body { get; } = Fold(HelpMarkdown.ToPlainText(topic.Body));
    }
}
