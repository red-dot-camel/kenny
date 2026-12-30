namespace Kenny.Core.Documents;

/// <summary>Splits page text into overlapping passages for retrieval, preferring paragraph and sentence boundaries.</summary>
public static class PageChunker
{
    public const int TargetLength = 1_600;
    public const int Overlap = 200;
    const int MinimumLength = TargetLength / 2;

    /// <summary>A passage as a range of the page text; the text itself is never copied into the index.</summary>
    public readonly record struct Chunk(int Start, int Length);

    public static IReadOnlyList<Chunk> Split(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var chunks = new List<Chunk>();
        var start = SkipWhitespace(text, 0);
        while (start < text.Length)
        {
            var end = text.Length - start <= TargetLength ? text.Length : BreakPoint(text, start);
            var length = TrimmedLength(text, start, end);
            if (length > 0)
                chunks.Add(new(start, length));
            if (end >= text.Length)
                break;
            start = SkipWhitespace(text, OverlapStart(text, start, end));
        }
        return chunks;
    }

    static int BreakPoint(string text, int start)
    {
        var limit = start + TargetLength;
        var floor = start + MinimumLength;
        var paragraph = text.LastIndexOf("\n\n", limit - 1, limit - floor, StringComparison.Ordinal);
        if (paragraph > floor)
            return paragraph;
        for (var i = limit - 1; i > floor; i--)
            if (text[i] == '\n' || (text[i] == ' ' && text[i - 1] is '.' or '!' or '?'))
                return i;
        for (var i = limit - 1; i > floor; i--)
            if (char.IsWhiteSpace(text[i]))
                return i;
        return char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit;
    }

    // The next passage begins on a word, so that a retrieved passage never opens mid-word.
    static int OverlapStart(string text, int start, int end)
    {
        var candidate = Math.Max(start + 1, end - Overlap);
        var word = candidate;
        while (word < end && !char.IsWhiteSpace(text[word]))
            word++;
        if (word < end)
            return word;
        return char.IsLowSurrogate(text[candidate]) ? candidate + 1 : candidate;
    }

    static int SkipWhitespace(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
            index++;
        return index;
    }

    static int TrimmedLength(string text, int start, int end)
    {
        while (end > start && char.IsWhiteSpace(text[end - 1]))
            end--;
        return end - start;
    }
}
