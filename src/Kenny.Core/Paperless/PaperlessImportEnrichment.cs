using Kenny.Core.Documents;

namespace Kenny.Core.Paperless;

/// <summary>A validated metadata proposal and Kenny OCR outputs, ready for filing.</summary>
public sealed class PaperlessImportEnrichment : IAsyncDisposable
{
    public string? Title { get; init; }
    public string Summary { get; init; } = "";
    public DateOnly? Date { get; init; }
    public string? Correspondent { get; init; }
    public string? DocumentType { get; init; }
    public bool UseAiTitle { get; init; } = true;
    public bool UseAiSummary { get; init; } = true;
    public bool UseAiDate { get; init; } = true;
    public bool UseAiCorrespondent { get; init; } = true;
    public bool UseAiDocumentType { get; init; } = true;
    public IReadOnlyList<DocumentFiling.Page> Pages { get; init; } = [];
    public Stream? ArchivePdf { get; init; }
    public IReadOnlyList<Stream> Previews { get; init; } = [];
    public string? Problem { get; init; }

    public async ValueTask DisposeAsync()
    {
        if (ArchivePdf is not null)
            await ArchivePdf.DisposeAsync().ConfigureAwait(false);
        foreach (var preview in Previews)
            await preview.DisposeAsync().ConfigureAwait(false);
    }
}
