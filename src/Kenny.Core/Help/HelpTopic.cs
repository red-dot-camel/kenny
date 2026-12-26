namespace Kenny.Core.Help;

/// <summary>One help topic in one language. Category, order, related topics and page mappings come from the English file.</summary>
/// <param name="Id">Stable identifier; the address is <c>/help/{Id}</c>.</param>
/// <param name="Title">Topic title in the topic's language.</param>
/// <param name="Category">One of <see cref="HelpCategories.All"/>.</param>
/// <param name="Order">Position within the category.</param>
/// <param name="Summary">One sentence shown in lists and search results.</param>
/// <param name="Body">Markdown subset, see <see cref="HelpMarkdown"/>.</param>
/// <param name="Keywords">Extra search words, such as synonyms.</param>
/// <param name="Related">Identifiers of related topics.</param>
/// <param name="Pages">Application paths this topic explains, see <see cref="HelpPages"/>.</param>
public sealed record HelpTopic(
    string Id,
    string Title,
    string Category,
    int Order,
    string Summary,
    string Body,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<string> Related,
    IReadOnlyList<string> Pages);
