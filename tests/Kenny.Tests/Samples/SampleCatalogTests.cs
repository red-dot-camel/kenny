using Kenny.Core.Documents;
using Kenny.Core.Samples;
using Kenny.Core.Tags;

namespace Kenny.Tests.Samples;

public sealed class SampleCatalogTests
{
    static CancellationToken Ct => Xunit.TestContext.Current.CancellationToken;

    public static string SamplesFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var samples = Path.Combine(folder.FullName, "docs", "assets", "samples");
            if (Directory.Exists(samples))
                return samples;
        }
        throw new DirectoryNotFoundException("docs/assets/samples was not found above the test output.");
    }

    [Fact]
    public void English_and_German_sets_are_installed()
    {
        Assert.Equal(["de", "en"], new SampleCatalogs(SamplesFolder()).Languages());
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task A_set_has_200_documents_with_complete_precomputed_metadata(string language)
    {
        var catalogs = new SampleCatalogs(SamplesFolder());
        var set = await catalogs.LoadAsync(language, Ct);

        Assert.NotNull(set);
        Assert.Equal(language, set.Language);
        Assert.Equal(200, set.Documents.Count);
        Assert.Equal(200, set.Documents.Select(d => d.File).Distinct(StringComparer.Ordinal).Count());
        var standardTags = DefaultTags.For(language).Select(tag => tag.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var document in set.Documents)
        {
            Assert.True(File.Exists(catalogs.PdfPath(language, document.File)), document.File);
            Assert.False(string.IsNullOrWhiteSpace(document.Title), document.File);
            Assert.False(string.IsNullOrWhiteSpace(document.Summary), document.File);
            Assert.False(string.IsNullOrWhiteSpace(document.Correspondent), document.File);
            Assert.False(string.IsNullOrWhiteSpace(document.Type), document.File);
            Assert.NotNull(document.Date);
            Assert.NotEmpty(document.Tags);
            Assert.All(document.Tags, tag => Assert.Contains(tag, standardTags));
            Assert.NotEmpty(document.Pages);
            Assert.All(document.Pages, page => Assert.False(string.IsNullOrWhiteSpace(page.Text), document.File));
            Assert.All(document.Pages, page =>
                Assert.Contains(page.Engine, new[] { PageTextEngine.Embedded, PageTextEngine.Tesseract }));
            Assert.All(document.Fields, field => Assert.True(field.Kind switch
            {
                DocumentFieldKind.Text => field.Text is not null,
                DocumentFieldKind.Date => field.Date is not null,
                DocumentFieldKind.Money => field.Number is not null && field.Currency is not null,
                _ => false,
            }, $"{document.File}: {field.Name}"));
        }
    }

    [Fact]
    public async Task A_field_keeps_one_type_and_each_language_uses_its_own_field_names()
    {
        var catalogs = new SampleCatalogs(SamplesFolder());
        var english = (await catalogs.LoadAsync("en", Ct))!.Documents.SelectMany(d => d.Fields).ToList();
        var german = (await catalogs.LoadAsync("de", Ct))!.Documents.SelectMany(d => d.Fields).ToList();

        Assert.All(english.Concat(german).GroupBy(f => f.Name), group => Assert.Single(group.Select(f => f.Kind).Distinct()));
        Assert.Empty(english.Select(f => f.Name).Intersect(german.Select(f => f.Name)));
        Assert.Contains("Amount", english.Select(f => f.Name));
        Assert.Contains("Rechnungsbetrag", german.Select(f => f.Name));
    }

    [Fact]
    public async Task A_catalog_cannot_reach_files_outside_its_language_folder()
    {
        using var folder = new TempFolder();
        var catalogs = new SampleCatalogs(folder.Path);

        Assert.Null(catalogs.PdfPath("en", "../de/secret.pdf"));
        Assert.Null(catalogs.PdfPath("../en", "a.pdf"));
        Assert.NotNull(catalogs.PdfPath("en", "a.pdf"));
        Assert.Null(await catalogs.LoadAsync("../en", Ct));
        Assert.Null(await catalogs.LoadAsync("fr", Ct));
    }
}
