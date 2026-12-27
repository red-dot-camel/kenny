using System.Text;
using Kenny.Core.Rules;

namespace Kenny.Core.Documents;

/// <summary>Conservative display-name cleanup and deterministic normalization for correspondent identity.</summary>
public static class CorrespondentNames
{
    public static string Clean(string? name) => Text.Clean(name?.Normalize(NormalizationForm.FormKC));

    public static string Normalize(string? name)
    {
        var clean = Text.Casefold(Clean(name).Normalize(NormalizationForm.FormKC));
        var result = new StringBuilder(clean.Length);
        foreach (var rune in clean.EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune) || Rune.IsNumber(rune))
                result.Append(rune.ToString());
        }
        return result.ToString();
    }

    public static string[] Tokens(string? name) =>
        [.. Text.Words(Clean(name)).Select(Text.Casefold).Where(token => token.Length > 0).Distinct(StringComparer.Ordinal)];
}
