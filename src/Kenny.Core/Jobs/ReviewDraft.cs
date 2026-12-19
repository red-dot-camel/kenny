using Kenny.Core.Configuration;

namespace Kenny.Core.Jobs;

/// <summary>
/// The values the person in the review sets, saved as <see cref="JobFolders.ReviewDraft"/> in the job folder (never in the
/// job store: titles and summaries are document content). Names as Paperless shows them; IDs are resolved at upload.
/// </summary>
public sealed class ReviewDraft
{
    public string Title { get; set; } = "";

    /// <summary>Issue date as <c>YYYY-MM-DD</c>, or empty.</summary>
    public string Date { get; set; } = "";

    public string Correspondent { get; set; } = "";
    public string DocumentType { get; set; } = "";
    public List<string> Tags { get; init; } = [];

    /// <summary>One entry per custom field of <c>context.json</c>; an empty value is not written.</summary>
    public List<DraftField> Fields { get; init; } = [];

    /// <summary>Becomes the note <c>KI · …</c>; empty writes no note.</summary>
    public string Summary { get; set; } = "";

    /// <summary>Whose text Paperless indexes: Tesseract's text layer, or Mistral's text written as the document content.</summary>
    public OcrEngine FullText { get; set; } = OcrEngine.Tesseract;
}

/// <summary>A custom field value as the person sees it, before it becomes the Paperless form (<c>EUR123.45</c>, <c>YYYY-MM-DD</c>).</summary>
public sealed class DraftField
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
}
