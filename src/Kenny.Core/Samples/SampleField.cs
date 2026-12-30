using Kenny.Core.Documents;

namespace Kenny.Core.Samples;

/// <summary>A custom field value; only the member matching <see cref="Kind"/> is set.</summary>
public sealed record SampleField(
    string Name,
    DocumentFieldKind Kind,
    string? Text = null,
    DateOnly? Date = null,
    decimal? Number = null,
    string? Currency = null);
