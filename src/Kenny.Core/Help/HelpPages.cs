namespace Kenny.Core.Help;

/// <summary>
/// Page patterns of a topic: an absolute path such as <c>/research</c>, or a prefix ending in <c>/*</c> such as
/// <c>/jobs/*</c> that matches everything below it. An exact path wins over a prefix, a longer prefix over a shorter one.
/// </summary>
public static class HelpPages
{
    public static bool IsValidPattern(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (!pattern.StartsWith('/') || pattern.Contains("//", StringComparison.Ordinal)
            || pattern.AsSpan().ContainsAny('?', '#', ' ') || !string.Equals(pattern, pattern.ToLowerInvariant(), StringComparison.Ordinal))
            return false;
        var star = pattern.IndexOf('*', StringComparison.Ordinal);
        if (star >= 0)
            return star == pattern.Length - 1 && pattern.EndsWith("/*", StringComparison.Ordinal);
        return pattern == "/" || !pattern.EndsWith('/');
    }

    /// <summary>The path without query, fragment, case or trailing slash; the root stays <c>/</c>.</summary>
    public static string Normalize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var end = path.AsSpan().IndexOfAny('?', '#');
        var trimmed = (end >= 0 ? path[..end] : path).Trim().TrimEnd('/').ToLowerInvariant();
        return trimmed.StartsWith('/') ? trimmed : "/" + trimmed;
    }

    /// <summary>How well <paramref name="pattern"/> fits <paramref name="path"/>: -1 for no match, otherwise higher is more specific.</summary>
    public static int Match(string pattern, string path)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var normalized = Normalize(path);
        if (pattern.EndsWith("/*", StringComparison.Ordinal))
        {
            var prefix = pattern[..^1];
            return normalized.StartsWith(prefix, StringComparison.Ordinal) && normalized.Length > prefix.Length ? pattern.Length : -1;
        }

        return normalized == pattern ? int.MaxValue : -1;
    }
}
