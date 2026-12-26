using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Kenny.Core.Help;

/// <summary>
/// Renders the small Markdown subset of help topics to HTML: <c>##</c> and <c>###</c> headings, paragraphs, <c>-</c> and
/// <c>1.</c> lists, <c>&gt;</c> notes, <c>**bold**</c>, <c>*italic*</c>, <c>`code`</c> and links. Every character of the
/// source is HTML-encoded, so raw HTML in a topic is shown as text. Only <c>help:{id}</c> and absolute paths of this
/// application are links; any other target (for example an external address or <c>javascript:</c>) renders as plain text.
/// </summary>
public static partial class HelpMarkdown
{
    public const string TopicScheme = "help:";

    [GeneratedRegex(@"\[(?<text>[^\]]+)\]\((?<target>[^)\s]*)\)|\*\*(?<bold>.+?)\*\*|\*(?<em>[^*\s][^*]*?)\*|`(?<code>[^`]+)`")]
    private static partial Regex Inline();

    [GeneratedRegex(@"\[[^\]]+\]\((?<target>[^)\s]*)\)")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"^(?<number>\d+)\.\s+(?<text>.*)$")]
    private static partial Regex Numbered();

    /// <summary>The target of a link to a topic, or null when <paramref name="target"/> is not a topic link.</summary>
    public static string? TopicId(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.StartsWith(TopicScheme, StringComparison.Ordinal) ? target[TopicScheme.Length..] : null;
    }

    /// <summary>Every link target in <paramref name="markdown"/>, for validation.</summary>
    public static IReadOnlyList<string> Targets(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        return [.. LinkPattern().Matches(markdown).Select(m => m.Groups["target"].Value)];
    }

    /// <summary>Whether a link target is one Kenny renders as a link: a topic link or an absolute path of this application.</summary>
    public static bool IsAllowedTarget(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return TopicId(target) is not null
            || (target.StartsWith('/') && !target.StartsWith("//", StringComparison.Ordinal) && !target.Contains('\\', StringComparison.Ordinal));
    }

    /// <summary>The HTML for <paramref name="markdown"/>. Headings start at level 2; the page supplies the topic's own heading.</summary>
    public static string ToHtml(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var html = new StringBuilder();
        var paragraph = new List<string>();
        string? list = null;

        void FlushParagraph(string tag = "p")
        {
            if (paragraph.Count == 0)
                return;
            html.Append('<').Append(tag).Append('>').Append(Render(string.Join(' ', paragraph))).Append("</").Append(tag).Append('>');
            paragraph.Clear();
        }

        void CloseList()
        {
            if (list is null)
                return;
            html.Append("</").Append(list).Append('>');
            list = null;
        }

        void Item(string kind, string text)
        {
            FlushParagraph();
            if (list != kind)
            {
                CloseList();
                html.Append('<').Append(kind).Append('>');
                list = kind;
            }

            html.Append("<li>").Append(Render(text)).Append("</li>");
        }

        var quote = false;
        foreach (var raw in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                FlushParagraph(quote ? "blockquote" : "p");
                quote = false;
                CloseList();
            }
            else if (line.StartsWith("### ", StringComparison.Ordinal) || line.StartsWith("## ", StringComparison.Ordinal))
            {
                FlushParagraph(quote ? "blockquote" : "p");
                quote = false;
                CloseList();
                var level = line.StartsWith("###", StringComparison.Ordinal) ? 3 : 2;
                html.Append("<h").Append(level).Append('>').Append(Render(line[(level + 1)..].Trim())).Append("</h").Append(level).Append('>');
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                Item("ul", line[2..].Trim());
            }
            else if (Numbered().Match(line) is { Success: true } number)
            {
                Item("ol", number.Groups["text"].Value);
            }
            else if (line.StartsWith('>'))
            {
                if (!quote)
                    FlushParagraph();
                CloseList();
                quote = true;
                paragraph.Add(line[1..].Trim());
            }
            else
            {
                if (quote)
                {
                    FlushParagraph("blockquote");
                    quote = false;
                }

                CloseList();
                paragraph.Add(line);
            }
        }

        FlushParagraph(quote ? "blockquote" : "p");
        CloseList();
        return html.ToString();
    }

    /// <summary>The text of <paramref name="markdown"/> without markup, for searching.</summary>
    public static string ToPlainText(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var text = LinkPattern().Replace(markdown, m => m.Value[1..m.Value.IndexOf(']', StringComparison.Ordinal)]);
        return Regex.Replace(text, @"[*`>#]|^\s*(-|\d+\.)\s+", " ", RegexOptions.Multiline, TimeSpan.FromSeconds(1));
    }

    static string Render(string text)
    {
        var html = new StringBuilder();
        var position = 0;
        foreach (var match in Inline().Matches(text).Cast<Match>())
        {
            html.Append(WebUtility.HtmlEncode(text[position..match.Index]));
            position = match.Index + match.Length;
            if (match.Groups["bold"].Success)
                html.Append("<strong>").Append(Render(match.Groups["bold"].Value)).Append("</strong>");
            else if (match.Groups["em"].Success)
                html.Append("<em>").Append(Render(match.Groups["em"].Value)).Append("</em>");
            else if (match.Groups["code"].Success)
                html.Append("<code>").Append(WebUtility.HtmlEncode(match.Groups["code"].Value)).Append("</code>");
            else
                html.Append(Link(match.Groups["text"].Value, match.Groups["target"].Value));
        }

        return html.Append(WebUtility.HtmlEncode(text[position..])).ToString();
    }

    static string Link(string text, string target)
    {
        var label = Render(text);
        if (!IsAllowedTarget(target))
            return label;
        var href = TopicId(target) is { } id ? "/help/" + Uri.EscapeDataString(id) : target;
        return $"<a href=\"{WebUtility.HtmlEncode(href)}\">{label}</a>";
    }
}
