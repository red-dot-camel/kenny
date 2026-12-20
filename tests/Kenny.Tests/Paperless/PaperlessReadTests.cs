using Kenny.Core.Paperless;
using Kenny.Tests.Jobs;

namespace Kenny.Tests.Paperless;

/// <summary>The reads Kenny keeps for the later import (docs/paperless-import-notes.md).</summary>
public sealed class PaperlessReadTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Labels_and_custom_fields_are_read_with_the_service_token()
    {
        await using var harness = new JobHarness();
        harness.Paperless.AddLabel(harness.Paperless.Tags, "Steuer");
        harness.Paperless.AddField("Rechnungsbetrag", "monetary");

        var tags = await harness.PaperlessClient.LabelsAsync(LabelKind.Tag, retry: false, Ct);
        var fields = await harness.PaperlessClient.CustomFieldsAsync(retry: false, Ct);

        Assert.Equal(["Steuer"], tags.Value?.Select(t => t.Name));
        Assert.Equal(("Rechnungsbetrag", "monetary"), (fields.Value?.Single().Name, fields.Value?.Single().DataType));
    }

    [Fact]
    public async Task Document_content_is_read_only_when_asked_for()
    {
        await using var harness = new JobHarness();
        var stored = harness.Paperless.AddDocument("Testrechnung");

        var without = await harness.PaperlessClient.DocumentAsync(stored.Id, withContent: false, Ct);
        var with = await harness.PaperlessClient.DocumentAsync(stored.Id, withContent: true, Ct);

        Assert.Equal("Testrechnung", without.Value?.Title);
        Assert.Null(without.Value?.Content);
        Assert.Equal(stored.Content, with.Value?.Content);
    }

    [Fact]
    public async Task Kenny_never_writes_to_paperless()
    {
        await using var harness = new JobHarness();
        harness.Paperless.AddDocument("Testrechnung");

        await harness.PaperlessClient.LabelsAsync(LabelKind.Correspondent, retry: false, Ct);
        await harness.PaperlessClient.CustomFieldsAsync(retry: false, Ct);
        await harness.PaperlessClient.DocumentAsync(harness.Paperless.Documents[0].Id, withContent: true, Ct);

        Assert.NotEmpty(harness.Paperless.Requests);
        Assert.All(harness.Paperless.Requests, r => Assert.StartsWith("GET ", r, StringComparison.Ordinal));
    }
}
