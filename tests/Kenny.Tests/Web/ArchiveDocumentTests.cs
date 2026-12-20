using System.Net;
using Kenny.Core.Access;
using Kenny.Core.Archive;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Web;

public sealed class ArchiveDocumentTests
{
    static readonly Dictionary<string, string?> Settings = new()
    {
        ["Kenny:Paperless:Url"] = "http://paperless-dev-webserver-1:8000",
        ["Kenny:Ocr:TestDocumentsOnly"] = "true",
    };
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static ReadOnlySpan<byte> Bytes => "Synthetic archive bytes"u8;

    [Fact]
    public async Task Archive_page_and_asset_are_opened_by_document_access_without_job_folders()
    {
        await using var app = new KennyWebFactory(Settings);
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await AddTestAccountsAsync(databases);
        var blobs = app.Services.GetRequiredService<ArchiveBlobStore>();
        var writer = app.Services.GetRequiredService<DocumentWriter>();
        using var original = new MemoryStream(Bytes.ToArray());
        using var preview = new MemoryStream(Bytes.ToArray());
        var id = await writer.FileAsync(new DocumentFiling(
            new("synthetic-import", "outside-jobs", 1), 42, "Synthetic archived title",
            [new(1, 9, [new(PageTextEngine.Tesseract, "Synthetic archived title")])],
            [
                new(DocumentAssetKind.Original, "application/pdf", original, [new(1, 1)]),
                new(DocumentAssetKind.Preview, "image/jpeg", preview, [new(1, 1)]),
            ]), Ct);

        using var client = app.CreateClient();
        var html = await client.GetStringAsync(new Uri($"/archive/{id}", UriKind.Relative), Ct);
        Assert.Contains("Correct metadata", html, StringComparison.Ordinal);
        Assert.Contains("Source page 9", html, StringComparison.Ordinal);
        Assert.Contains($"archive/{id}/assets/", html, StringComparison.Ordinal);
        Assert.Contains("Confirm correction", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Discard job", html, StringComparison.Ordinal);

        var read = Assert.IsType<DocumentDetails>(await new DocumentReader(databases).GetAsync(id,
            new SignedInUser(42, TestUser.Username, "Test User", true, "test"), Ct));
        var asset = read.Assets.Single(a => a.Kind == DocumentAssetKind.Original);
        using var response = await client.GetAsync(new Uri($"/archive/{id}/assets/{asset.Id}", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(Bytes.ToArray(), await response.Content.ReadAsByteArrayAsync(Ct));
        using var direct = await blobs.OpenOriginalAsync(asset.Sha256, Ct);
    }

    [Fact]
    public async Task Private_archive_page_and_assets_are_indistinguishable_from_missing_documents()
    {
        await using var app = new KennyWebFactory(Settings);
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await AddTestAccountsAsync(databases);
        var writer = app.Services.GetRequiredService<DocumentWriter>();
        using var original = new MemoryStream(Bytes.ToArray());
        var id = await writer.FileAsync(new DocumentFiling(
            new("synthetic-import", "private", 1), 43, "Private specimen",
            [new(1, 1, [])],
            [new(DocumentAssetKind.Original, "application/pdf", original, [])]), Ct);
        var assetId = await GetAssetIdAsync(databases, id);
        using var client = app.CreateClient();

        var page = await client.GetStringAsync(new Uri($"/archive/{id}", UriKind.Relative), Ct);
        using var file = await client.GetAsync(new Uri($"/archive/{id}/assets/{assetId}", UriKind.Relative), Ct);

        Assert.Contains("Document not found", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Private specimen", page, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, file.StatusCode);
    }

    static async Task AddTestAccountsAsync(IDbContextFactory<KennyDb> databases)
    {
        await using var db = await databases.CreateDbContextAsync(Ct);
        db.Accounts.AddRange(
            new Account
            {
                Id = 42,
                Username = TestUser.Username,
                NormalizedUsername = "TESTER",
                DisplayName = "Test User",
                IsAdmin = true,
                SecurityStamp = "test"
            },
            new Account
            {
                Id = 43,
                Username = "other",
                NormalizedUsername = "OTHER",
                DisplayName = "Other User",
                SecurityStamp = "other"
            });
        await db.SaveChangesAsync(Ct);
    }

    static async Task<Guid> GetAssetIdAsync(IDbContextFactory<KennyDb> databases, Guid id)
    {
        await using var db = await databases.CreateDbContextAsync(Ct);
        return await db.Set<DocumentAsset>().Where(a => a.DocumentId == id).Select(a => a.Id).SingleAsync(Ct);
    }
}
