namespace Kenny.Core.Paperless;

/// <summary>The labels and custom field definitions Paperless has, for the review screen and the upload.</summary>
public sealed record PaperlessCatalog(
    IReadOnlyList<PaperlessLabel> Correspondents,
    IReadOnlyList<PaperlessLabel> DocumentTypes,
    IReadOnlyList<PaperlessLabel> Tags,
    IReadOnlyList<PaperlessCustomField> CustomFields)
{
    public IReadOnlyList<PaperlessLabel> Labels(LabelKind kind) => kind switch
    {
        LabelKind.Correspondent => Correspondents,
        LabelKind.DocumentType => DocumentTypes,
        _ => Tags,
    };
}
