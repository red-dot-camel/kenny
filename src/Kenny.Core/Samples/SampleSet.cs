namespace Kenny.Core.Samples;

/// <summary>A language-specific collection of sample documents, read from <c>&lt;language&gt;/catalog.json</c>.</summary>
public sealed record SampleSet(string Language, string Label, IReadOnlyList<SampleDocumentEntry> Documents);
