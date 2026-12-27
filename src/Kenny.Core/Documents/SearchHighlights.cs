using System.Text;

namespace Kenny.Core.Documents;

/// <summary>
/// Finds the matching words in an original text and cuts a short passage around them. It works on the text itself, so a
/// passage shows what is written there, as plain-text spans without markup.
/// </summary>
internal sealed class SearchHighlights
{
    const int WindowLength = 100;
    const int Context = 40;
    const int LongestGap = 4;

    readonly Dictionary<string, (int Group, string? Part)> _words = new(StringComparer.Ordinal);
    readonly List<(int Group, string Joined)> _joined = [];
    readonly List<(int Group, string Word)> _beginnings = [];

    readonly record struct Mark(int Start, int End, int Group);

    /// <summary>Highlights these folded words completely.</summary>
    public void AddWhole(int group, IEnumerable<string> words)
    {
        foreach (var word in words)
            _words.TryAdd(word, (group, null));
    }

    /// <summary>Highlights <paramref name="part"/> inside longer words where it is written the same way, or else the word.</summary>
    public void AddPart(int group, string part, IEnumerable<string> words)
    {
        foreach (var word in words)
            _words.TryAdd(word, (group, part));
    }

    /// <summary>Highlights the beginning of longer words where it is written in as many letters, or else the word.</summary>
    public void AddBeginning(int group, string word) => _beginnings.Add((group, word));

    /// <summary>Highlights consecutive words that together read like this, whatever divides them.</summary>
    public void AddJoined(int group, string joined) => _joined.Add((group, joined));

    /// <summary>The best passage and the number of groups of the query in the whole text; null when nothing matches.</summary>
    public (IReadOnlyList<DocumentSearchHit.Span> Spans, int Groups)? Passage(string text)
    {
        var marks = Marks(text);
        if (marks.Count == 0)
            return null;
        var (first, last, best) = (0, 0, (Groups: 0, Marks: 0));
        for (int from = 0, to = 0; from < marks.Count; from++)
        {
            to = Math.Max(to, from);
            while (to + 1 < marks.Count && marks[to + 1].End - marks[from].Start <= WindowLength)
                to++;
            var found = (marks[from..(to + 1)].Select(mark => mark.Group).Distinct().Count(), to - from + 1);
            if (found.CompareTo(best) > 0)
                (first, last, best) = (from, to, found);
        }
        return (Cut(text, marks[first..(last + 1)]), marks.Select(mark => mark.Group).Distinct().Count());
    }

    List<Mark> Marks(string text)
    {
        var tokens = SearchText.Tokens(text);
        var marks = new List<Mark>();
        for (var index = 0; index < tokens.Count; index++)
        {
            if (MarkAt(text, tokens, index) is not { } mark)
                continue;
            marks.Add(mark);
            while (index + 1 < tokens.Count && tokens[index + 1].Start < mark.End)
                index++;
        }
        return marks;
    }

    Mark? MarkAt(string text, List<SearchText.Token> tokens, int index)
    {
        var token = tokens[index];
        Mark? longest = null;
        foreach (var (group, joined) in _joined)
            if (EndOfJoined(tokens, index, joined) is { } end && (longest is null || end > longest.Value.End))
                longest = new(token.Start, end, group);
        if (longest is not null)
            return longest;
        if (!_words.TryGetValue(token.Word, out var word))
        {
            foreach (var (group, beginning) in _beginnings)
                if (token.Word.StartsWith(beginning, StringComparison.Ordinal))
                    return new(token.Start, SearchText.Fold(text[token.Start..Math.Min(token.End, token.Start + beginning.Length)]) == beginning
                        ? token.Start + beginning.Length : token.End, group);
            return null;
        }
        if (word.Part is { } part && text.IndexOf(part, token.Start, token.End - token.Start, StringComparison.OrdinalIgnoreCase) is >= 0 and var start)
            return new(start, start + part.Length, word.Group);
        return new(token.Start, token.End, word.Group);
    }

    static int? EndOfJoined(List<SearchText.Token> tokens, int index, string joined)
    {
        var matched = 0;
        for (var next = index; next < tokens.Count; next++)
        {
            if (next > index && tokens[next].Start - tokens[next - 1].End > LongestGap)
                return null;
            var word = tokens[next].Word;
            if (matched + word.Length > joined.Length || string.CompareOrdinal(joined, matched, word, 0, word.Length) != 0)
                return null;
            matched += word.Length;
            if (matched == joined.Length)
                return tokens[next].End;
        }
        return null;
    }

    static List<DocumentSearchHit.Span> Cut(string text, List<Mark> marks)
    {
        var start = marks[0].Start <= Context ? 0 : BreakAfter(text, marks[0].Start - Context, marks[0].Start);
        var end = marks[^1].End + Context >= text.Length ? text.Length : BreakBefore(text, marks[^1].End + Context, marks[^1].End);
        var spans = new List<DocumentSearchHit.Span>();
        void Add(string part, bool highlighted)
        {
            if (part.Length > 0)
                spans.Add(new(part, highlighted));
        }

        var position = start;
        foreach (var mark in marks)
        {
            Add((position == start && start > 0 ? "… " : "") + OneLine(text[position..mark.Start]), false);
            Add(OneLine(text[mark.Start..mark.End]), true);
            position = mark.End;
        }
        Add(OneLine(text[position..end]) + (end < text.Length ? " …" : ""), false);
        return spans;
    }

    static int BreakAfter(string text, int from, int limit)
    {
        for (var index = from; index < limit; index++)
            if (char.IsWhiteSpace(text[index]))
                return index + 1;
        return limit;
    }

    static int BreakBefore(string text, int from, int limit)
    {
        for (var index = from; index > limit; index--)
            if (char.IsWhiteSpace(text[index]))
                return index;
        return limit;
    }

    /// <summary>Line breaks, tabs and control characters become single spaces.</summary>
    static string OneLine(string text)
    {
        var line = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (!char.IsWhiteSpace(character) && !char.IsControl(character))
                line.Append(character);
            else if (line.Length == 0 || line[^1] != ' ')
                line.Append(' ');
        }
        return line.ToString();
    }
}
