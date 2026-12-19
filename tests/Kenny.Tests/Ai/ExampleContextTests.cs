using System.Text.Json.Nodes;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Rules;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kenny.Tests.Ai;

public sealed class ExampleContextTests
{
    // Development reads kenny's synthetic example; the handover's example is the format reference from OmNom.
    static readonly string Example = Path.Combine(AppContext.BaseDirectory, "examples", "context.example.json");
    static readonly string HandoverExample = Path.Combine(AppContext.BaseDirectory, "docs", "context.example.json");

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Example_context_loads_and_builds_a_prompt()
    {
        var context = ArchiveContext.Load(Example);

        var prompt = MetadataPrompt.System(context, "Rechnung der Musterfirma");

        Assert.Contains("\"typen\":[\"Rechnung\"", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Handover_example_passes_the_check_and_offers_its_tags()
    {
        var context = ArchiveContext.Load(HandoverExample);

        Assert.Contains("Versicherung", context.TagRuleNames);
        Assert.Contains("Lena", context.Persons);
        Assert.Contains(context.Vehicles, v => v.Name == "Familienauto");
    }

    [Theory]
    [InlineData("tagregeln")]
    [InlineData("personenregel")]
    [InlineData("zusatzfelder")]
    public void Missing_key_is_named(string key)
    {
        var raw = Raw();
        raw.Remove(key);

        var ex = Assert.Throws<FormatException>(() => ArchiveContext.Parse(raw.ToJsonString()));

        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("eigene_namen", "\"Max Muster\"", "'eigene_namen' must be a list of strings")]
    [InlineData("personenregel", "[\"Regel\"]", "'personenregel' must be a string")]
    [InlineData("haushalte", "{\"Musterweg\":\"Max\"}", "'haushalte' must be an object of string lists")]
    [InlineData("fahrzeuge", "{\"Familienauto\":\"MU-ST 123\"}", "'fahrzeuge' must be an object of objects")]
    [InlineData("zielbetrieb", "{}", "missing key: zielbetrieb.titel")]
    [InlineData("korrespondenten", "{\"regel\":\"Gegenpartei\"}", "missing key: korrespondenten.bankhinweise")]
    public void Key_of_the_wrong_type_is_named_without_its_value(string key, string value, string expected)
    {
        var raw = Raw();
        raw[key] = JsonNode.Parse(value);

        var ex = Assert.Throws<FormatException>(() => ArchiveContext.Parse(raw.ToJsonString()));

        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Muster", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("MU-ST", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Communities_as_objects_and_a_title_scheme_as_object_are_accepted()
    {
        // The shapes of the owner's file (synthetic values): it failed the first version of the check.
        var raw = Raw();
        raw["gemeinschaften"] = JsonNode.Parse("""{"WEG Beispielstraße":{"beschreibung":"Eigentümergemeinschaft","mitglieder":["Max","Erika"]}}""");
        raw["zielbetrieb"] = JsonNode.Parse("""{"titel":{"schema":"Typ – Gegenstand","beispiel":"Rechnung – Bürostuhl","regel":"ohne Gegenpartei","freigabe":"immer"}}""");

        var context = ArchiveContext.Parse(raw.ToJsonString());

        Assert.Contains("WEG Beispielstraße", context.Communities);
        Assert.Contains("\"schema\":\"Typ – Gegenstand\"", MetadataPrompt.System(context, "Rechnung"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Startup_check_accepts_a_valid_context()
    {
        await Check(HandoverExample).StartAsync(Ct);
    }

    [Fact]
    public async Task Startup_check_refuses_a_missing_file()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "context.json");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Check(path).StartAsync(Ct));

        Assert.Contains("not found", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Startup_check_refuses_a_context_without_tag_rules()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "context.json");
        var raw = Raw();
        raw.Remove("tagregeln");
        await File.WriteAllTextAsync(path, raw.ToJsonString(), Ct);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Check(path).StartAsync(Ct));

        Assert.Contains("tagregeln", ex.Message, StringComparison.Ordinal);
    }

    static JsonObject Raw() => (JsonObject)JsonNode.Parse(File.ReadAllText(HandoverExample))!; // the example is an object

    static ArchiveContextCheck Check(string path) =>
        new(Options.Create(new KennyOptions { Context = { File = path } }), NullLogger<ArchiveContextCheck>.Instance);
}
