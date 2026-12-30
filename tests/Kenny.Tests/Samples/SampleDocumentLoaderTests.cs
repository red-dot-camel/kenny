using Kenny.Core.Access;
using Kenny.Core.Documents;
using Kenny.Core.Samples;
using Kenny.Core.Settings;
using Kenny.Tests.Data;
using Kenny.Tests.Jobs;
using Kenny.Tests.Web;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Samples;

public sealed class SampleDocumentLoaderTests
{
    static CancellationToken Ct => Xunit.TestContext.Current.CancellationToken;

    const string Catalog = """
        {"language":"en","label":"English","documents":[
          {"file":"a.pdf","title":"Invoice – Test – January 2023","summary":"An invoice.","date":"2023-01-14",
           "correspondent":"Alderwick Home Services","type":"Invoice","tags":["Home","Insurance"],
           "fields":[{"name":"Amount","kind":"Money","number":12.5,"currency":"GBP"},
                     {"name":"Due date","kind":"Date","date":"2023-02-13"},
                     {"name":"Reference","kind":"Text","text":"INV-1"}],
           "pages":[{"engine":"Embedded","text":"first page"},{"engine":"Tesseract","text":"second page"}]},
          {"file":"b.pdf","title":"Receipt","summary":"A receipt.","date":"2023-02-01",
           "correspondent":"Copperfern Market","type":"Receipt","tags":["Purchases & warranties"],"fields":[],
           "pages":[{"engine":"Embedded","text":"receipt page"}]}]}
        """;

    static string Folder(TempFolder temp)
    {
        var language = Path.Combine(temp.Path, "samples", "en");
        Directory.CreateDirectory(language);
        File.WriteAllText(Path.Combine(language, "catalog.json"), Catalog);
        File.WriteAllBytes(Path.Combine(language, "a.pdf"), SyntheticPdf.Text("first page", "second page"));
        File.WriteAllBytes(Path.Combine(language, "b.pdf"), SyntheticPdf.Text("receipt page"));
        return Path.Combine(temp.Path, "samples");
    }

    static async Task<SampleLoadStatus> FinishedAsync(SampleDocumentLoader loader)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        while (loader.Status.State == SampleLoadState.Running)
            await Task.Delay(100, timeout.Token);
        return loader.Status;
    }

    [Fact]
    public async Task Adding_a_set_files_the_precomputed_metadata_once_and_can_erase_first()
    {
        Tools.SkipUnlessPdfToolsAreInstalled();
        using var temp = new TempFolder();
        await using var root = new KennyWebFactory(new Dictionary<string, string?>());
        await using var app = root.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton(new SampleCatalogs(Folder(temp)))));
        using var client = app.CreateClient();
        var admin = (await app.Services.GetRequiredService<AccountService>()
            .CreateAsync("admin", null, "synthetic-password-1", true, null, Ct)).Account!;
        var loader = app.Services.GetRequiredService<SampleDocumentLoader>();
        var databases = app.Services.GetRequiredService<IDbContextFactory<Kenny.Core.Data.KennyDb>>();

        Assert.Equal(["en"], loader.Languages());
        Assert.Equal(SampleStartOutcome.Started, await loader.StartAsync(admin, "en", false, null, null, Ct));
        var first = await FinishedAsync(loader);

        Assert.Equal(new SampleLoadStatus(SampleLoadState.Completed, "en", 2, 2, 0, 0), first);
        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            var invoice = await db.Documents
                .Include(d => d.Correspondent).Include(d => d.Type).Include(d => d.Tags)
                .Include(d => d.Fields).ThenInclude(f => f.Field)
                .Include(d => d.Pages).ThenInclude(p => p.Texts)
                .Include(d => d.Assets)
                .SingleAsync(d => d.Title == "Invoice – Test – January 2023", Ct);
            Assert.Equal(new DateOnly(2023, 1, 14), invoice.DocumentDate);
            Assert.Equal("Invoice", invoice.Type?.Name);
            Assert.Equal(["Home", "Insurance"], invoice.Tags.Select(t => t.Name).Order().ToArray());
            Assert.Equal(["Amount", "Due date", "Reference"], invoice.Fields.Select(f => f.Field.Name).Order().ToArray());
            Assert.Equal(12.5m, invoice.Fields.Single(f => f.Field.Name == "Amount").Number);
            Assert.Equal(["Embedded", "Tesseract"], invoice.Pages.OrderBy(p => p.Number).SelectMany(p => p.Texts).Select(t => t.Engine).ToArray());
            Assert.Single(invoice.Assets, a => a.Kind == DocumentAssetKind.Original);
            Assert.Equal(2, invoice.Assets.Count(a => a.Kind == DocumentAssetKind.Preview));
            Assert.True(invoice.HouseholdVisible);
            Assert.Equal(2, await db.Documents.CountAsync(Ct));
            Assert.Equal(0, await db.Costs.CountAsync(Ct));
        }

        Assert.Equal(SampleStartOutcome.Started, await loader.StartAsync(admin, "en", false, null, null, Ct));
        Assert.Equal(new SampleLoadStatus(SampleLoadState.Completed, "en", 2, 0, 2, 0), await FinishedAsync(loader));

        Assert.Equal(SampleStartOutcome.Refused, await loader.StartAsync(admin, "en", true, "wrong", null, Ct));
        await using (var db = await databases.CreateDbContextAsync(Ct))
            Assert.Equal(2, await db.Documents.CountAsync(Ct));
        Assert.Equal(SampleStartOutcome.Started, await loader.StartAsync(admin, "en", true, "DELETE DOCUMENTS", null, Ct));
        Assert.Equal(new SampleLoadStatus(SampleLoadState.Completed, "en", 2, 2, 0, 0), await FinishedAsync(loader));
        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            Assert.Equal(2, await db.Documents.CountAsync(Ct));
            // The erase truncates the stored context; without it the next start would import the configured file into an
            // archive whose fields it does not know and refuse to come up.
            Assert.True(await db.Settings.AnyAsync(row => row.Key == ArchiveContextStore.Key, Ct));
        }
    }

    [Fact]
    public async Task Adding_a_set_is_refused_for_unknown_languages_and_non_admins()
    {
        using var temp = new TempFolder();
        await using var root = new KennyWebFactory(new Dictionary<string, string?>());
        await using var app = root.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton(new SampleCatalogs(Folder(temp)))));
        using var client = app.CreateClient();
        var accounts = app.Services.GetRequiredService<AccountService>();
        var admin = (await accounts.CreateAsync("admin", null, "synthetic-password-1", true, null, Ct)).Account!;
        var member = (await accounts.CreateAsync("member", null, "synthetic-password-1", false, admin.Id, Ct)).Account!;
        var loader = app.Services.GetRequiredService<SampleDocumentLoader>();

        Assert.Equal(SampleStartOutcome.UnknownLanguage, await loader.StartAsync(admin, "fr", false, null, null, Ct));
        Assert.Equal(SampleStartOutcome.Refused, await loader.StartAsync(member, "en", false, null, null, Ct));
        Assert.Equal(SampleStartOutcome.Refused, await loader.StartAsync(null, "en", false, null, null, Ct));
        Assert.Equal(SampleLoadState.Idle, loader.Status.State);
    }
}
