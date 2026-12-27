using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Kenny.Core.Documents;

/// <summary>
/// Folds and splits text exactly as <c>kenny_search_vector</c> does in PostgreSQL, so that query words and highlighted
/// words equal the indexed ones. A test compares the two; change both or neither.
/// </summary>
internal static partial class SearchText
{
    /// <summary>A stretch of letters or of digits in the original text, with its indexed form.</summary>
    public readonly record struct Token(int Start, int End, string Word);

    /// <summary>Lower case without accents, umlauts written out, and words joined again that a line break had divided.</summary>
    public static string Fold(string value)
    {
        var text = Invisible().Replace(value.Normalize(NormalizationForm.FormKC), "");
        text = DividedWord().Replace(text, "").ToLowerInvariant();
        var folded = new StringBuilder(text.Length + 8);
        foreach (var character in text)
        {
            _ = character switch
            {
                'ä' or 'æ' => folded.Append("ae"),
                'ö' or 'œ' => folded.Append("oe"),
                'ü' => folded.Append("ue"),
                'ß' => folded.Append("ss"),
                'ø' => folded.Append('o'),
                'ł' => folded.Append('l'),
                // .NET keeps the capital, PostgreSQL does not.
                'İ' => folded.Append('i'),
                _ => folded.Append(character),
            };
        }
        return Accent().Replace(folded.ToString().Normalize(NormalizationForm.FormKD), "");
    }

    /// <summary>The words and numbers of a text in order.</summary>
    public static List<Token> Tokens(string text)
    {
        var tokens = new List<Token>();
        for (var index = 0; index < text.Length;)
        {
            var kind = KindAt(text, index);
            if (kind is not (Kind.Letter or Kind.Digit))
            {
                index++;
                continue;
            }
            var start = index;
            while (index < text.Length)
            {
                var next = KindAt(text, index);
                if (next == kind || next == Kind.Attached)
                    index += char.IsHighSurrogate(text[index]) ? 2 : 1;
                else if (kind == Kind.Letter && DivisionHere().Match(text, index) is { Success: true } divided)
                    index += divided.Length;
                else
                    break;
            }
            index = Math.Min(index, text.Length);
            var word = Fold(text[start..index]);
            if (word.Length > 0)
                tokens.Add(new(start, index, word));
        }
        return tokens;
    }

    /// <summary>Whether two texts consist of the same words in the same order.</summary>
    public static bool SameWords(string left, string right) =>
        Tokens(left).Select(token => token.Word).SequenceEqual(Tokens(right).Select(token => token.Word), StringComparer.Ordinal);

    enum Kind { Other, Letter, Digit, Attached }

    static Kind KindAt(string text, int index)
    {
        var character = text[index];
        // Folding also makes digits of full-width and raised ones.
        if (char.IsAsciiDigit(character) || (character > '\u007F' && char.IsNumber(character)
            && character.ToString().Normalize(NormalizationForm.FormKC) is [>= '0' and <= '9']))
            return Kind.Digit;
        if (char.IsLetter(text, index))
            return Kind.Letter;
        return character is '\u00AD' or '\u2060' or '\uFEFF' or (>= '\u200B' and <= '\u200D')
            || char.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark ? Kind.Attached : Kind.Other;
    }

    [GeneratedRegex("[\u00AD\u200B-\u200D\u2060\uFEFF]")]
    private static partial Regex Invisible();

    const string Division = @"(?<=\p{L})[-\u2010\u2011\u00AC][ \t]*\r?\n[ \t]*(?!(?:und|oder|bzw|and|or)\b)(?=\p{Ll})";

    [GeneratedRegex(Division)]
    private static partial Regex DividedWord();

    // Anchored, or it would look through the rest of the text after every word.
    [GeneratedRegex(@"\G" + Division)]
    private static partial Regex DivisionHere();

    [GeneratedRegex("[\u0300-\u036F]")]
    private static partial Regex Accent();
}
