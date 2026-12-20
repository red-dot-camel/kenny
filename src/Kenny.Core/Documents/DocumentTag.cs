namespace Kenny.Core.Documents;

/// <summary>An archive tag shared by documents.</summary>
public sealed class DocumentTag
{
    public int Id { get; init; }
    public required string Name { get; set; }
}
