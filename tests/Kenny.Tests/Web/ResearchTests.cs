using System.Net;
using System.Text.Json;
using Kenny.Core.Access;
using Kenny.Core.Archive;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Research;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Web;

public sealed class ResearchTests
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    static readonly Dictionary<string, string?> Settings = new()
    {
        ["Kenny:Paperless:Url"] = "http://paperless-dev-webserver-1:8000",
        ["Kenny:Ocr:TestDocumentsOnly"] = "true",
    };
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Research_page_resumes_the_saved_selection_and_download_routes_are_private()
    {
        await using var app = new KennyWebFactory(Settings);
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            db.Accounts.Add(new Account
            {
                Id = 42,
                Username = TestUser.Username,
                NormalizedUsername = "TESTER",
                DisplayName = "Test User",
                IsAdmin = true,
                SecurityStamp = "test",
            });
            await db.SaveChangesAsync(Ct);
        }
        var blobs = app.Services.GetRequiredService<ArchiveBlobStore>();
        await using var bytes = new MemoryStream("Synthetic web research original"u8.ToArray());
        var sha256 = await blobs.StoreOriginalAsync(bytes, Ct);
        var document = new Document
        {
            Id = Guid.Parse("00000000-0000-0000-0000-000000000055"),
            OwnerId = 42,
            Source = "synthetic-web",
            SourceItemId = "research-page",
            Title = "Synthetic research page",
            Summary = "A resumable selection",
        };
        var page = new DocumentPage
        {
            Number = 1,
            SourceNumber = 1,
        };
        page.Texts.Add(new DocumentPageText
        {
            Engine = PageTextEngine.Embedded,
            Text = "Synthetic resumable text",
        });
        document.Pages.Add(page);
        document.Assets.Add(new DocumentAsset
        {
            Kind = DocumentAssetKind.Original,
            Sha256 = sha256,
            MediaType = "application/pdf",
        });
        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            db.Documents.Add(document);
            await db.SaveChangesAsync(Ct);
        }

        var caller = new SignedInUser(42, TestUser.Username, "Test User", true, "test");
        var workspace = app.Services.GetRequiredService<ResearchWorkspaceService>();
        await workspace.SaveAsync(new()
        {
            Filters = new DocumentSearchRequest { Text = "resumable" },
            SelectedIds = [document.Id],
            GroupBy = ResearchGroupBy.Type,
        }, caller, Ct);

        using var client = app.CreateClient();
        var html = await client.GetStringAsync(new Uri("/research", UriKind.Relative), Ct);
        Assert.Contains("Research", html, StringComparison.Ordinal);
        Assert.Contains("1 selected", html, StringComparison.Ordinal);
        Assert.Contains("Synthetic research page", html, StringComparison.Ordinal);
        Assert.Contains("review drafts are excluded", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Export selection", html, StringComparison.Ordinal);
        Assert.Contains("Download originals", html, StringComparison.Ordinal);

        using var export = await client.GetAsync(new Uri("/research/selection.json", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.True(export.Headers.CacheControl?.NoStore);
        Assert.Equal("kenny-research-selection.json", export.Content.Headers.ContentDisposition?.FileNameStar);
        var body = JsonSerializer.Deserialize<ResearchExport>(await export.Content.ReadAsByteArrayAsync(Ct), Json);
        Assert.Equal([document.Id], Assert.IsType<ResearchExport>(body).Documents.Select(d => d.Id));

        using var download = await client.GetAsync(new Uri("/research/selection.zip", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.True(download.Headers.CacheControl?.NoStore);
        Assert.Equal("application/zip", download.Content.Headers.ContentType?.MediaType);
    }
}
