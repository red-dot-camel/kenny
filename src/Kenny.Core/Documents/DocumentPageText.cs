namespace Kenny.Core.Documents;

/// <summary>One engine's text for a stable page; an absent result is not an empty result.</summary>
public sealed class DocumentPageText
{
    public Guid PageId { get; init; }
    public required string Engine { get; init; }
    public required string Text { get; init; }
}
