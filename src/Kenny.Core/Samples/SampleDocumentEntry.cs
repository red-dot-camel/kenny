namespace Kenny.Core.Samples;

/// <summary>One synthetic PDF with the metadata and page text that Kenny would otherwise obtain through OCR and AI.</summary>
public sealed record SampleDocumentEntry(
    string File,
    string Title,
    string Summary,
    DateOnly? Date,
    string? Correspondent,
    string? Type,
    IReadOnlyList<string> Tags,
    IReadOnlyList<SampleField> Fields,
    IReadOnlyList<SamplePage> Pages);
