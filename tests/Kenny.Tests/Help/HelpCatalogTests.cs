using System.Globalization;
using Kenny.Core.Help;

namespace Kenny.Tests.Help;

[Trait("Area", "help")]
public sealed class HelpCatalogTests
{
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en");
    static readonly CultureInfo De = CultureInfo.GetCultureInfo("de");

    static string Source(string id, string body = "Text.", string extra = "") =>
        $"---\nid: {id}\ntitle: Title {id}\ncategory: getting-started\norder: 1\nsummary: Summary.\n{extra}---\n{body}\n";

    static HelpCatalog Build(params (string Name, string Text)[] english) =>
        HelpCatalog.FromSources(english.Select(e => new HelpSource("en", e.Name, e.Text)));

    [Fact]
    public void Shipped_content_has_no_problems()
    {
        Assert.Empty(HelpCatalog.Default.Problems);
        Assert.NotEmpty(HelpCatalog.Default.Topics(En));
    }

    [Fact]
    public void Every_topic_is_translated_and_ids_are_unique()
    {
        var english = HelpCatalog.Default.Topics(En).Select(t => t.Id).ToList();
        Assert.Equal(english.Count, english.Distinct().Count());
        Assert.Equal(english.Order(), HelpCatalog.Default.Topics(De).Select(t => t.Id).Order());
    }

    [Fact]
    public void Every_category_has_a_topic_and_every_topic_a_known_category()
    {
        var categories = HelpCatalog.Default.Topics(En).Select(t => t.Category).ToHashSet();
        Assert.Subset(HelpCategories.All.ToHashSet(), categories);
        Assert.Equal(HelpCategories.All.Count, categories.Count);
    }

    [Theory]
    [InlineData("/", "scan-and-upload")]
    [InlineData("/ask", "ask-kenny")]
    [InlineData("/home", "scan-and-upload")]
    [InlineData("/inbox", "inbox-and-attention")]
    [InlineData("/inbox/history", "inbox-and-attention")]
    [InlineData("/archive/42", "edit-document-metadata")]
    [InlineData("/research", "search-and-research")]
    [InlineData("/research/ask", "ask-kenny")]
    [InlineData("/settings/Tags/", "tags")]
    [InlineData("/maintenance?x=1", "maintenance")]
    public void Pages_resolve_to_their_topic(string path, string id) =>
        Assert.Equal(id, HelpCatalog.Default.ForPage(path, En)?.Id);

    [Fact]
    public void Unmapped_pages_have_no_topic() =>
        Assert.Null(HelpCatalog.Default.ForPage("/nowhere", En));

    [Fact]
    public void Unknown_topic_is_not_found()
    {
        Assert.Null(HelpCatalog.Default.Find("does-not-exist", En));
        Assert.Null(HelpCatalog.Default.Find("", En));
    }

    [Fact]
    public void Exact_page_beats_prefix_page()
    {
        var catalog = HelpCatalog.FromSources(
        [
            new("en", "getting-started", Source("getting-started")),
            new("en", "a", Source("a", extra: "pages: /x/*\n")),
            new("en", "b", Source("b", extra: "pages: /x/special\n")),
            new("de", "getting-started", $"---\nid: getting-started\ntitle: T\nsummary: S\n---\nText.\n"),
            new("de", "a", $"---\nid: a\ntitle: T\nsummary: S\n---\nText.\n"),
            new("de", "b", $"---\nid: b\ntitle: T\nsummary: S\n---\nText.\n"),
        ]);
        Assert.Empty(catalog.Problems);
        Assert.Equal("b", catalog.ForPage("/x/special", En)?.Id);
        Assert.Equal("a", catalog.ForPage("/x/other", En)?.Id);
    }

    [Fact]
    public void Search_finds_topics_and_ignores_case_and_diacritics()
    {
        Assert.Contains(HelpCatalog.Default.Search("OCR", En), t => t.Id == "processing-and-ocr");
        Assert.Contains(HelpCatalog.Default.Search("papierkorb", De), t => t.Id == "delete-and-trash");
        Assert.Empty(HelpCatalog.Default.Search("zzzqqqxxx", En));
        Assert.Empty(HelpCatalog.Default.Search("   ", En));
    }

    [Fact]
    public void Duplicate_ids_broken_links_and_bad_mappings_are_reported()
    {
        var catalog = Build(
            ("a", Source("a", "See [x](help:missing).", "related: ghost\npages: /ok, bad\n")),
            ("a2", Source("a")));
        Assert.NotEmpty(catalog.Problems);
        Assert.Contains(catalog.Problems, p => p.Contains("missing", StringComparison.Ordinal) || p.Contains("ghost", StringComparison.Ordinal));
        Assert.Contains(catalog.Problems, p => p.Contains("bad", StringComparison.Ordinal));
        Assert.True(catalog.Problems.Count >= 3);
    }

    [Fact]
    public void Markdown_never_emits_raw_html_or_unsafe_links()
    {
        var html = HelpMarkdown.ToHtml("<script>alert(1)</script> **b** [x](javascript:alert(1)) [y](https://evil.test) [z](//evil.test) [ok](help:tags) ![i](/a.png)");
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href=\"javascript", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href=\"http", html, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"//", html, StringComparison.Ordinal);
        Assert.Contains("<strong>b</strong>", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/help/tags\"", html, StringComparison.Ordinal);
    }
}
