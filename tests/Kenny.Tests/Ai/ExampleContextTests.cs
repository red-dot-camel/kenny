using Kenny.Core.Ai;
using Kenny.Core.Rules;

namespace Kenny.Tests.Ai;

public sealed class ExampleContextTests
{
    // Development reads the synthetic example, so it must stay a valid context.json.
    static readonly string Example = Path.Combine(AppContext.BaseDirectory, "examples", "context.example.json");

    [Fact]
    public void Example_context_loads_and_builds_a_prompt()
    {
        var context = ArchiveContext.Load(Example);

        var prompt = MetadataPrompt.System(context, "Rechnung der Musterfirma");

        Assert.Contains("\"typen\":[\"Rechnung\"", prompt, StringComparison.Ordinal);
    }
}
