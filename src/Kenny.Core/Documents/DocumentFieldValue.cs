namespace Kenny.Core.Documents;

/// <summary>A typed archive value. Missing fields have no row; money uses a decimal and currency code.</summary>
public sealed class DocumentFieldValue
{
    public Guid DocumentId { get; init; }
    public int FieldId { get; init; }
    public required DocumentFieldKind Kind { get; init; }
    public required DocumentField Field { get; init; }
    public string? Text { get; init; }
    public DateOnly? Date { get; init; }
    public long? WholeNumber { get; init; }
    public decimal? Number { get; init; }
    public bool? Boolean { get; init; }
    public string? Currency { get; init; }
}
