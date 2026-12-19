using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Jobs;
using Kenny.Core.Paperless;
using Kenny.Core.Rules;

namespace Kenny.Tests.Jobs;

public sealed class ReviewDraftTests
{
    static readonly MarkerOptions Marker = new();
    static readonly ArchiveContext Context = ArchiveContext.Load(JobHarness.ParityContext);

    static Proposal Proposal(string title = "Rechnung Bürostuhl – Musterfirma") =>
        new(ModelReply.Parse($$"""{"titel":"{{title}}","korrespondent":"Musterfirma GmbH","kurz":" Rechnung über einen Bürostuhl. ","tags":[],"felder":[]}"""),
            new ReviewResult(
                new ProposedValues("2024-03-01", "Musterfirma GmbH", "Rechnung", [new("Rechnungsbetrag", "123,45 EUR")], ["Versicherung"]),
                [], [], ReviewStatus.Proposal, null, false));

    static PaperlessCatalog Catalog(params string[] correspondents) => new(
        correspondents.Select((name, i) => new PaperlessLabel(i + 1, name)).ToList(), [], [],
        [new PaperlessCustomField(50, "Quelle", "string"), new PaperlessCustomField(51, "Rechnungsbetrag", "monetary"), new PaperlessCustomField(52, "Fälligkeit", "date")]);

    static ReviewDraft Valid() => new()
    {
        Title = "Rechnung Bürostuhl",
        Date = "2024-03-01",
        Correspondent = "Musterfirma GmbH",
        Fields = { new DraftField { Name = "Rechnungsbetrag", Value = "123,45 EUR" } },
    };

    [Fact]
    public void Draft_takes_the_accepted_values_and_drops_the_correspondent_from_the_title()
    {
        var draft = ReviewDrafts.Create(Proposal(), Context, hasMistralText: false);

        Assert.Equal("Rechnung Bürostuhl", draft.Title);
        Assert.Equal("2024-03-01", draft.Date);
        Assert.Equal("Musterfirma GmbH", draft.Correspondent);
        Assert.Equal("Rechnung", draft.DocumentType);
        Assert.Equal(["Versicherung"], draft.Tags);
        Assert.Equal("Rechnung über einen Bürostuhl.", draft.Summary);
        Assert.Equal("123,45 EUR", draft.Fields.Single(f => f.Name == "Rechnungsbetrag").Value);
        Assert.Equal(OcrEngine.Tesseract, draft.FullText);
    }

    [Fact]
    public void Draft_lists_every_custom_field_of_the_context()
    {
        var draft = ReviewDrafts.Create(Proposal(), Context, hasMistralText: false);

        Assert.Equal(Context.CustomFields.Select(f => f.Name), draft.Fields.Select(f => f.Name));
        Assert.Contains(draft.Fields, f => f.Name == "Zahlungsbetrag" && f.Value.Length == 0);
    }

    [Fact]
    public void Paperless_indexes_mistral_text_by_default_when_there_is_one()
    {
        Assert.Equal(OcrEngine.Mistral, ReviewDrafts.Create(Proposal(), Context, hasMistralText: true).FullText);
    }

    [Fact]
    public void Draft_without_a_proposal_is_empty_for_filing_by_hand()
    {
        var draft = ReviewDrafts.Create(null, Context, hasMistralText: false);

        Assert.Equal("", draft.Title);
        Assert.Empty(draft.Tags);
        Assert.All(draft.Fields, f => Assert.Equal("", f.Value));
    }

    [Fact]
    public void Valid_draft_has_no_problems() =>
        Assert.Empty(ReviewDrafts.Validate(Valid(), Context, Catalog("Musterfirma GmbH"), Marker));

    [Fact]
    public void Empty_and_overlong_titles_are_problems()
    {
        var draft = Valid();
        draft.Title = " ";
        Assert.Contains(ReviewDrafts.Validate(draft, Context, null, Marker), p => p.Kind == DraftProblemKind.TitleMissing);
        draft.Title = new string('x', 129);
        Assert.Contains(ReviewDrafts.Validate(draft, Context, null, Marker), p => p.Kind == DraftProblemKind.TitleTooLong);
    }

    [Theory]
    [InlineData("2024-02-30")]
    [InlineData("01.03.2024")]
    public void Invalid_date_is_a_problem(string date)
    {
        var draft = Valid();
        draft.Date = date;

        Assert.Contains(ReviewDrafts.Validate(draft, Context, null, Marker), p => p.Kind == DraftProblemKind.DateInvalid);
    }

    [Fact]
    public void Name_matching_several_legal_forms_is_unclear()
    {
        var draft = Valid();
        draft.Correspondent = "Musterfirma";

        var problems = ReviewDrafts.Validate(draft, Context, Catalog("Musterfirma GmbH", "Musterfirma AG"), Marker);

        Assert.Contains(problems, p => p.Kind == DraftProblemKind.CorrespondentUnclear);
    }

    [Fact]
    public void Amount_without_a_currency_is_a_field_problem()
    {
        var draft = Valid();
        draft.Fields[0].Value = "123,45";

        var problem = Assert.Single(ReviewDrafts.Validate(draft, Context, Catalog("Musterfirma GmbH"), Marker));

        Assert.Equal(new DraftProblem(DraftProblemKind.FieldInvalid, "Rechnungsbetrag", FieldValueProblem.AmountOrCurrencyUnclear), problem);
    }

    [Fact]
    public void Field_or_marker_missing_in_paperless_is_named()
    {
        var draft = Valid();
        draft.Fields.Add(new DraftField { Name = "Rechnungsnummer", Value = "2024-118" });
        var catalog = Catalog("Musterfirma GmbH") with { CustomFields = [new PaperlessCustomField(51, "Rechnungsbetrag", "monetary")] };

        var missing = ReviewDrafts.Validate(draft, Context, catalog, Marker)
            .Where(p => p.Kind == DraftProblemKind.FieldMissingInPaperless).Select(p => p.Name);

        Assert.Equal(["Rechnungsnummer", "Quelle"], missing);
    }

    [Fact]
    public void Without_paperless_the_checks_that_need_it_wait_for_the_upload()
    {
        var draft = Valid();
        draft.Fields.Add(new DraftField { Name = "Unbekannt", Value = "x" });

        Assert.Empty(ReviewDrafts.Validate(draft, Context, null, Marker));
    }

    [Fact]
    public async Task Draft_is_created_once_and_then_read_back()
    {
        await using var harness = new JobHarness();
        await harness.PrepareAsync();
        var id = await harness.SeedReviewAsync(Valid());
        harness.Folders.Remove(id, JobFolders.ReviewDraft);

        var created = await harness.Drafts.GetOrCreateAsync(id, TestContext.Current.CancellationToken);
        created.Title = "Geändert";
        await harness.Drafts.SaveAsync(id, created, TestContext.Current.CancellationToken);

        Assert.Equal("Geändert", (await harness.Drafts.GetOrCreateAsync(id, TestContext.Current.CancellationToken)).Title);
    }
}
