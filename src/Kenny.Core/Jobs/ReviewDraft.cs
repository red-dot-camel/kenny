namespace Kenny.Core.Jobs;

/// <summary>
/// The values the person in the review sets, saved as <see cref="JobFolders.ReviewDraft"/> in the job folder (never in the
/// job store: titles and summaries are document content). Labels are names; the archive (phase 3) resolves them.
/// </summary>
public sealed class ReviewDraft
{
    /// <summary>The saved revision. Saving starts with the revision loaded by this browser and increments it atomically.</summary>
    public int Revision { get; set; }

    public string Title { get; set; } = "";

    /// <summary>Issue date as <c>YYYY-MM-DD</c>, or empty.</summary>
    public string Date { get; set; } = "";

    public string Correspondent { get; set; } = "";
    public string DocumentType { get; set; } = "";
    public List<string> Tags { get; init; } = [];

    /// <summary>One entry per custom field of <c>context.json</c>; an empty value is not written.</summary>
    public List<DraftField> Fields { get; init; } = [];

    public string Summary { get; set; } = "";
}

/// <summary>A custom field value as the person enters it (<c>EUR123.45</c>, <c>YYYY-MM-DD</c>).</summary>
public sealed class DraftField
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
}
