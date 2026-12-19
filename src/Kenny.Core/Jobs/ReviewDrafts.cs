using System.Text.Json;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Paperless;
using Kenny.Core.Rules;

namespace Kenny.Core.Jobs;

/// <summary>
/// Creates, stores and checks the <see cref="ReviewDraft"/> of a job (docs/design.md, "Review screen").
/// The first read fills it from the AI proposal with the values the checks accepted; held-back values stay empty.
/// </summary>
public sealed class ReviewDrafts(JobFolders folders, JobProcessor processor, ArchiveContextProvider contexts)
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>The stored draft, or null before the review screen created one.</summary>
    public async Task<ReviewDraft?> GetAsync(string jobId, CancellationToken cancellationToken)
    {
        var json = await folders.ReadTextAsync(jobId, JobFolders.ReviewDraft, cancellationToken).ConfigureAwait(false);
        return json is null ? null : JsonSerializer.Deserialize<ReviewDraft>(json, Json);
    }

    /// <summary>The stored draft, or a new one from the proposal, stored at once so every device sees the same.</summary>
    public async Task<ReviewDraft> GetOrCreateAsync(string jobId, CancellationToken cancellationToken)
    {
        if (await GetAsync(jobId, cancellationToken).ConfigureAwait(false) is { } draft)
            return draft;
        var proposal = await processor.ProposalAsync(jobId, cancellationToken).ConfigureAwait(false);
        draft = Create(proposal, contexts.Get(), folders.Exists(jobId, JobFolders.MistralText));
        await SaveAsync(jobId, draft, cancellationToken).ConfigureAwait(false);
        return draft;
    }

    public Task SaveAsync(string jobId, ReviewDraft draft, CancellationToken cancellationToken) =>
        folders.WriteAsync(jobId, JobFolders.ReviewDraft, JsonSerializer.SerializeToUtf8Bytes(draft, Json), cancellationToken);

    /// <summary>
    /// A draft from the proposal: the title without a trailing correspondent (OmNom <c>without_party</c>), the accepted
    /// values, an entry for every custom field of the context, and Mistral's text for Paperless when there is one.
    /// </summary>
    public static ReviewDraft Create(Proposal? proposal, ArchiveContext? context, bool hasMistralText)
    {
        var proposed = proposal?.Review?.Proposed;
        var reply = proposal?.Reply;
        var correspondent = proposed?.Correspondent ?? "";
        var draft = new ReviewDraft
        {
            Title = reply is null ? "" : Partners.WithoutParty(Text.Clean(reply.Title), [correspondent, reply.Correspondent]),
            Date = proposed?.Date ?? "",
            Correspondent = correspondent,
            DocumentType = proposed?.DocumentType ?? "",
            Summary = reply?.Summary.Trim() ?? "",
            FullText = hasMistralText ? OcrEngine.Mistral : OcrEngine.Tesseract,
        };
        draft.Tags.AddRange(proposed?.Tags.Distinct(StringComparer.Ordinal) ?? []);
        var values = proposed?.Fields.ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal) ?? [];
        foreach (var field in context?.CustomFields ?? [])
            draft.Fields.Add(new DraftField { Name = field.Name, Value = values.GetValueOrDefault(field.Name) ?? "" });
        // Fields the checks accepted that the context does not list (it changed meanwhile) are kept, so nothing is lost.
        foreach (var (name, value) in values.Where(v => draft.Fields.All(f => f.Name != v.Key)))
            draft.Fields.Add(new DraftField { Name = name, Value = value });
        return draft;
    }

    /// <summary>
    /// What stops the upload. Without the catalog (Paperless unreachable) the checks that need Paperless are skipped;
    /// the upload repeats them all.
    /// </summary>
    public static IReadOnlyList<DraftProblem> Validate(ReviewDraft draft, ArchiveContext? context, PaperlessCatalog? catalog, MarkerOptions marker)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(marker);
        var problems = new List<DraftProblem>();
        var title = Text.Clean(draft.Title);
        if (title.Length == 0)
            problems.Add(new DraftProblem(DraftProblemKind.TitleMissing));
        else if (Text.Length(title) > PaperlessValues.MaxTextLength)
            problems.Add(new DraftProblem(DraftProblemKind.TitleTooLong));
        if (draft.Date.Trim().Length > 0 && Dates.ParseIso(draft.Date.Trim()) is null)
            problems.Add(new DraftProblem(DraftProblemKind.DateInvalid));

        foreach (var (label, name) in Labels(draft))
        {
            if (Text.Length(name) > PaperlessValues.MaxTextLength)
                problems.Add(new DraftProblem(DraftProblemKind.NameTooLong, label));
        }
        if (catalog is not null && Text.Clean(draft.Correspondent).Length > 0
            && CorrespondentMatch(draft.Correspondent, catalog).Kind == PartnerMatchKind.Unclear)
            problems.Add(new DraftProblem(DraftProblemKind.CorrespondentUnclear));

        foreach (var field in draft.Fields.Where(f => f.Value.Trim().Length > 0))
        {
            if (catalog is not null && Field(catalog, field.Name) is null)
            {
                problems.Add(new DraftProblem(DraftProblemKind.FieldMissingInPaperless, field.Name));
                continue;
            }
            var value = PaperlessValues.ForField(FieldType(field.Name, context, catalog), field.Value.Trim());
            if (value.Problem is { } problem)
                problems.Add(new DraftProblem(DraftProblemKind.FieldInvalid, field.Name, problem));
        }
        if (catalog is not null && Field(catalog, marker.Field) is null)
            problems.Add(new DraftProblem(DraftProblemKind.FieldMissingInPaperless, marker.Field));
        return problems;
    }

    /// <summary>The existing correspondent a name stands for, a new one, or unclear (OmNom <c>match_partners</c>).</summary>
    public static PartnerMatch CorrespondentMatch(string name, PaperlessCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var clean = Text.Clean(name);
        return Partners.Match([new(clean, 1)], catalog.Correspondents.Select(c => c.Name).ToList())[clean];
    }

    /// <summary>The existing label with this name: the exact name, else the only one that differs in case and spacing.</summary>
    public static PaperlessLabel? Label(IReadOnlyList<PaperlessLabel> labels, string name)
    {
        ArgumentNullException.ThrowIfNull(labels);
        var exact = labels.Where(l => l.Name == name).ToList();
        if (exact.Count == 0)
            exact = labels.Where(l => Text.Norm(l.Name) == Text.Norm(name)).ToList();
        return exact.Count == 1 ? exact[0] : null;
    }

    public static PaperlessCustomField? Field(PaperlessCatalog catalog, string name)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var exact = catalog.CustomFields.Where(f => f.Name == name).ToList();
        if (exact.Count == 0)
            exact = catalog.CustomFields.Where(f => Text.Norm(f.Name) == Text.Norm(name)).ToList();
        return exact.Count == 1 ? exact[0] : null;
    }

    /// <summary>The Paperless type of a custom field: as Paperless defines it, else from <c>context.json</c> (OmNom <c>FIELD_TYPES</c>).</summary>
    public static string FieldType(string name, ArchiveContext? context, PaperlessCatalog? catalog)
    {
        if (catalog is not null && Field(catalog, name) is { } field)
            return field.DataType;
        return context?.CustomFieldKind(name) switch
        {
            "Geldbetrag" => "monetary",
            "Datum" => "date",
            _ => "string",
        };
    }

    static IEnumerable<(string Label, string Name)> Labels(ReviewDraft draft)
    {
        if (Text.Clean(draft.Correspondent).Length > 0)
            yield return ("Korrespondent", Text.Clean(draft.Correspondent));
        if (Text.Clean(draft.DocumentType).Length > 0)
            yield return ("Typ", Text.Clean(draft.DocumentType));
        foreach (var tag in draft.Tags.Select(Text.Clean).Where(t => t.Length > 0))
            yield return ("Tag", tag);
    }
}
