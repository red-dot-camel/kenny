using System.Text.Json.Nodes;
using Kenny.Core.Ai;
using Kenny.Core.Rules;

namespace Kenny.Tests.Rules;

/// <summary>Where kenny differs from OmNom: configurable special cases, context loading, lenient replies.</summary>
public sealed class KennyRuleTests
{
    static ArchiveContext Context(Action<JsonObject>? change = null)
    {
        var raw = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Rules", "Parity", "context.json")))!.AsObject();
        change?.Invoke(raw);
        return ArchiveContext.Parse(raw.ToJsonString());
    }

    static ModelReply Reply(string correspondent = "", string correspondentQuote = "", params (string Name, string Quote)[] tags) =>
        new("Titel", null, "", correspondent, correspondentQuote, "Rechnung", "Rechnung", [.. tags.Select(t => new TagProposal(t.Name, t.Quote))],
            [], "Kurz.", "", "", []);

    [Fact]
    public void Vehicle_keyword_selects_the_vehicle_context()
    {
        var context = Context(raw => raw["fahrzeuge"]!["Wohnmobil"]!["stichworte"] = new JsonArray("kastenwagen"));

        var selected = ContextSelector.Select(context, "Angebot für Ihren KASTENWAGEN");

        Assert.Equal("Reisemobil 600", (string?)selected["Wohnmobil"]);
    }

    [Fact]
    public void Vehicles_configured_as_conflicting_cannot_both_be_tagged()
    {
        var context = Context(raw => raw["fahrzeugkonflikte"] = new JsonArray(new JsonArray("Wohnmobil", "Familienauto")));
        const string text = "Werkstatt: Wohnmobil und Familienauto";

        var result = Reviewer.Review(Reply(tags: [("Wohnmobil", "Wohnmobil"), ("Familienauto", "Familienauto")]), text, context);

        Assert.All(result.Checks.Where(c => c.Target.Kind == TargetKind.Tag), c => Assert.Equal(ReviewReason.VehicleConflict, c.Reason));
        Assert.Equal(ReviewStatus.NeedsReview, result.Status);
    }

    [Fact]
    public void The_other_vehicles_plate_in_the_text_is_a_conflict()
    {
        var context = Context(raw => raw["fahrzeugkonflikte"] = new JsonArray(new JsonArray("Wohnmobil", "Familienauto")));

        var result = Reviewer.Review(Reply(tags: [("Wohnmobil", "Wohnmobil")]), "Wohnmobil, Kennzeichen B-XY 123", context);

        Assert.Equal(ReviewReason.VehicleConflict, Assert.Single(result.Checks, c => c.Target.Kind == TargetKind.Tag).Reason);
    }

    [Fact]
    public void Without_configured_conflicts_both_vehicles_are_proposed()
    {
        var result = Reviewer.Review(Reply(tags: [("Wohnmobil", "Wohnmobil"), ("Familienauto", "Familienauto")]), "Wohnmobil und Familienauto", Context());

        Assert.Equal(["Wohnmobil", "Familienauto"], result.Proposed.Tags);
    }

    [Fact]
    public void Configured_spelling_replaces_an_accepted_correspondent()
    {
        var context = Context(raw => raw["korrespondenten"]!["schreibweisen"] = new JsonObject { ["beispielshop.de"] = "beispielshop.de AG" });

        var result = Reviewer.Review(Reply("Beispielshop.de GmbH & Co", "Beispielshop.de GmbH & Co"), "Beispielshop.de GmbH & Co, Rechnung", context);

        Assert.Equal("beispielshop.de AG", result.Proposed.Correspondent);
    }

    [Fact]
    public void Context_without_a_required_key_is_refused()
    {
        var ex = Assert.Throws<FormatException>(() => Context(raw => raw.Remove("zusatzfelder")));

        Assert.Contains("zusatzfelder", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Context_adds_the_two_fields_omnom_adds()
    {
        var context = Context();

        Assert.Equal("Geldbetrag", context.CustomFieldKind("Zahlungsbetrag"));
        Assert.Equal("Datum", context.CustomFieldKind("Ablesefrist"));
    }

    [Fact]
    public void The_example_context_in_the_repository_loads()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

        var context = ArchiveContext.Load(Path.Combine(root, "examples", "context.example.json"));

        Assert.NotEmpty(context.Persons);
    }

    [Fact]
    public void Reply_reads_non_strings_and_non_objects_leniently()
    {
        var reply = ModelReply.Parse("""
            {"titel":"T","datum":20240301,"datumsbeleg":5,"korrespondent":null,"typ":"Rechnung",
             "tags":["x",{"name":"Erika","beleg":"Erika"}],"felder":[{"name":"Rechnungsbetrag","wert":0},{"name":"Kundennummer","wert":"1"}],
             "kurz":"K","unsicher":true,"entscheidung":"","nicht_vorhanden":["datum",3]}
            """);

        Assert.Null(reply.Date);
        Assert.Equal("5", reply.DateQuote);
        Assert.Null(reply.Correspondent);
        Assert.Single(reply.Tags);
        Assert.Null(reply.Fields[0].Value);
        Assert.Null(reply.Fields[0].ValueForComparison);
        Assert.Equal("1", reply.Fields[1].Value);
        Assert.Equal("True", reply.Uncertain);
        Assert.Equal(["datum"], reply.NotPresent);
    }

    [Theory]
    [InlineData("Straße", "strasse")]
    [InlineData("  Ä\tB\u001Fc  ", "ä b c")]
    [InlineData("ﬁnanz", "finanz")]
    public void Norm_folds_case_like_python(string input, string expected)
    {
        Assert.Equal(expected, Text.Norm(input));
    }

    [Fact]
    public void Flat_drops_accents_and_punctuation()
    {
        Assert.Equal("mullerstrasse12", Text.Flat("Müller-Straße 12"));
    }
}
