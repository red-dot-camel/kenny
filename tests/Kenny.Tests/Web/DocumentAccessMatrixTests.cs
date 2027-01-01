using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Kenny.Core.Access;
using Kenny.Core.Archive;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Jobs;
using Kenny.Core.Maintenance;
using Kenny.Core.Research;
using Kenny.FakeScanner;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Web;

public sealed partial class DocumentAccessMatrixTests
{
    static readonly Dictionary<string, string?> Settings = new()
    {
        ["Kenny:Ocr:TestDocumentsOnly"] = "true",
    };

    const string Password = "synthetic-matrix-passphrase";
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_document_surface_uses_the_owner_household_admin_and_signed_out_matrix()
    {
        await using var app = new KennyWebFactory(Settings, signedIn: false);
        var accounts = app.Services.GetRequiredService<AccountService>();
        var admin = (await accounts.CreateAsync("matrix-admin", "Matrix admin", Password, true, null, Ct)).Account!;
        var owner = (await accounts.CreateAsync("matrix-owner", "Matrix owner", Password, false, null, Ct)).Account!;
        var household = (await accounts.CreateAsync("matrix-household", "Matrix household", Password, false, null, Ct)).Account!;
        using var adminClient = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var ownerClient = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var householdClient = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anonymousClient = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(adminClient, admin.Username, Password);
        await SignInAsync(ownerClient, owner.Username, Password);
        await SignInAsync(householdClient, household.Username, Password);

        var privateDocument = await FileAsync(app, owner, "Matrix private document", householdVisible: false, sharedOriginal: true);
        var householdDocument = await FileAsync(app, owner, "Matrix household document", householdVisible: true, sharedOriginal: true);
        var trashedDocument = await FileAsync(app, owner, "Matrix trashed document", householdVisible: true, sharedOriginal: false);
        trashedDocument = trashedDocument with { IsTrashed = true };
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<KennyDb>>().CreateDbContextAsync(Ct))
        {
            var row = await db.Documents.SingleAsync(document => document.Id == trashedDocument.Id, Ct);
            row.TrashedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(Ct);
        }

        var actors = new[]
        {
            new Actor("owner", owner, ownerClient),
            new Actor("household member", household, householdClient),
            new Actor("administrator", admin, adminClient),
            new Actor("signed out", null, anonymousClient),
        };
        var documents = new[] { privateDocument, householdDocument, trashedDocument };
        var reader = app.Services.GetRequiredService<DocumentReader>();
        var search = app.Services.GetRequiredService<DocumentSearch>();
        var workspace = app.Services.GetRequiredService<ResearchWorkspaceService>();
        var suggestions = app.Services.GetRequiredService<MaintenanceSuggestionService>();
        var deletions = app.Services.GetRequiredService<DocumentDeletionService>();
        var jobAccess = app.Services.GetRequiredService<JobAccess>();
        var inbox = app.Services.GetRequiredService<JobInbox>();
        var routes = documents.ToDictionary(document => document.Id, Routes);

        foreach (var actor in actors)
        {
            var visible = documents.Where(document => CanRead(actor.User, document)).ToArray();
            foreach (var document in documents)
            {
                var canRead = CanRead(actor.User, document);
                var details = await reader.GetAsync(document.Id, actor.User, Ct);
                Assert.Equal(canRead, details is not null);
                if (details is not null)
                    Assert.Contains(document.Text, details.Pages.SelectMany(page => page.Texts).Select(text => text.Text));
                foreach (var assetId in document.AssetIds.Values)
                    Assert.Equal(canRead, await reader.GetAssetAsync(document.Id, assetId, actor.User, Ct) is not null);
                Assert.Equal(canRead, await jobAccess.GetAsync(document.JobId, actor.User, Ct) is not null);
                foreach (var route in routes[document.Id])
                    await AssertRouteAsync(actor, document, route);
            }

            var found = await search.FindAsync(new DocumentSearchRequest { Limit = 100 }, actor.User, includeSemantic: false, Ct);
            Assert.Equal(visible.Length, found.Total);
            Assert.Equal(visible.Select(document => document.Id).Order(), found.Hits.Select(hit => hit.DocumentId).Order());

            var research = await workspace.SaveAsync(new ResearchWorkspaceState
            {
                Filters = new DocumentSearchRequest { Limit = 100 },
            }, actor.User, Ct);
            if (actor.User is null)
            {
                Assert.Null(research);
            }
            else
            {
                var snapshot = Assert.IsType<ResearchWorkspaceSnapshot>(research);
                Assert.Equal(visible.Select(document => document.Id).Order(),
                    snapshot.Groups.SelectMany(group => group.Previews).Select(preview => preview.DocumentId).Order());
            }

            var report = await suggestions.GetAsync(actor.User, Ct);
            Assert.Equal(visible.Length, report.VisibleDocumentCount);
            Assert.All(report.Suggestions.SelectMany(item => item.DocumentIds), id => Assert.Contains(visible, document => document.Id == id));

            var filteredInbox = await jobAccess.FilterAsync(await inbox.GetAsync(Ct), actor.User, Ct);
            Assert.Equal(visible.Select(document => document.JobId).Order(StringComparer.Ordinal),
                filteredInbox.History.Select(job => job.Id).Order(StringComparer.Ordinal));

            var trash = await deletions.TrashAsync(actor.User, Ct);
            if (actor.User?.Id == owner.Id)
                Assert.Equal(trashedDocument.Id, Assert.Single(trash!).Id);
            else if (actor.User is null)
                Assert.Null(trash);
            else
                Assert.Empty(trash!);

            await AssertCollectionPagesAsync(actor, documents);
        }

        foreach (var actor in actors.Where(actor => actor.User is not null))
        {
            var result = await workspace.SaveAsync(new ResearchWorkspaceState
            {
                SelectedIds = [householdDocument.Id],
            }, actor.User, Ct);
            Assert.Contains(householdDocument.Id,
                Assert.IsType<ResearchWorkspaceSnapshot>(result).SelectedDocuments.Select(document => document.Id));
        }
        await SetVisibilityAsync(app, householdDocument.Id, householdVisible: false);

        foreach (var actor in actors)
        {
            using var json = await actor.Client.GetAsync(new Uri("/research/selection.json", UriKind.Relative), Ct);
            using var zip = await actor.Client.GetAsync(new Uri("/research/selection.zip", UriKind.Relative), Ct);
            if (actor.User is null)
            {
                Assert.Equal(HttpStatusCode.Redirect, json.StatusCode);
                Assert.Equal(HttpStatusCode.Redirect, zip.StatusCode);
            }
            else if (actor.User.Id == owner.Id)
            {
                Assert.Equal(HttpStatusCode.OK, json.StatusCode);
                Assert.Contains(householdDocument.Title, await json.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
                Assert.Equal(HttpStatusCode.OK, zip.StatusCode);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, json.StatusCode);
                Assert.Equal(HttpStatusCode.Conflict, zip.StatusCode);
                Assert.DoesNotContain(householdDocument.Title, await json.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
            }
        }
    }

    static async Task AssertCollectionPagesAsync(Actor actor, IReadOnlyList<MatrixDocument> documents)
    {
        using var history = await actor.Client.GetAsync(new Uri("/inbox/history", UriKind.Relative), Ct);
        using var research = await actor.Client.GetAsync(new Uri("/research", UriKind.Relative), Ct);
        using var trash = await actor.Client.GetAsync(new Uri("/trash", UriKind.Relative), Ct);
        if (actor.User is null)
        {
            Assert.Equal(HttpStatusCode.Redirect, history.StatusCode);
            Assert.Equal(HttpStatusCode.Redirect, research.StatusCode);
            Assert.Equal(HttpStatusCode.Redirect, trash.StatusCode);
            return;
        }

        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        Assert.Equal(HttpStatusCode.OK, research.StatusCode);
        Assert.Equal(HttpStatusCode.OK, trash.StatusCode);
        var historyHtml = await history.Content.ReadAsStringAsync(Ct);
        var researchHtml = await research.Content.ReadAsStringAsync(Ct);
        var trashHtml = await trash.Content.ReadAsStringAsync(Ct);
        foreach (var document in documents)
        {
            var canRead = CanRead(actor.User, document);
            Assert.Equal(canRead, historyHtml.Contains(document.JobId, StringComparison.Ordinal));
            Assert.Equal(canRead, researchHtml.Contains(document.Title, StringComparison.Ordinal));
            Assert.Equal(document.IsTrashed && actor.User.Id == document.OwnerId,
                trashHtml.Contains(document.Title, StringComparison.Ordinal));
        }
    }

    static List<RouteProbe> Routes(MatrixDocument document)
    {
        var routes = new List<RouteProbe>();
        routes.Add(new("archive page", item => $"/archive/{item.Id}", _ => $"/archive/{Guid.Empty}", true, document.Title, null));
        AddAsset(DocumentAssetKind.Original, document.OriginalBytes);
        AddAsset(DocumentAssetKind.ArchivePdf, document.ArchivePdfBytes);
        AddAsset(DocumentAssetKind.Preview, document.PreviewBytes);
        routes.Add(new("archive thumbnail", item => $"/archive/{item.Id}/assets/{item.AssetIds[DocumentAssetKind.Preview]}/thumbnail",
            item => $"/archive/{Guid.Empty}/assets/{item.AssetIds[DocumentAssetKind.Preview]}/thumbnail", false, null, null, IsImage: true));
        routes.Add(new("finished job page", item => $"/jobs/{item.JobId}", _ => $"/jobs/{MissingJobId}", true,
            document.Id.ToString(), null));
        routes.Add(new("job page image", item => $"/jobs/{item.JobId}/pages/1", _ => $"/jobs/{MissingJobId}/pages/1",
            false, null, document.JobPageBytes));
        routes.Add(new("job thumbnail", item => $"/jobs/{item.JobId}/thumbnails/1", _ => $"/jobs/{MissingJobId}/thumbnails/1",
            false, null, null, IsImage: true));
        routes.Add(new("enhanced job page", item => $"/jobs/{item.JobId}/enhanced/1", _ => $"/jobs/{MissingJobId}/enhanced/1",
            false, null, document.EnhancedBytes));
        routes.Add(new("finished job PDF", item => $"/jobs/{item.JobId}/document.pdf", _ => $"/jobs/{MissingJobId}/document.pdf",
            false, null, document.JobPdfBytes));
        return routes;

        void AddAsset(DocumentAssetKind kind, byte[] bytes) =>
            routes.Add(new($"archive {kind} asset",
                item => $"/archive/{item.Id}/assets/{item.AssetIds[kind]}",
                item => $"/archive/{Guid.Empty}/assets/{item.AssetIds[kind]}", false, null, bytes));
    }

    static async Task AssertRouteAsync(Actor actor, MatrixDocument document, RouteProbe route)
    {
        using var response = await actor.Client.GetAsync(new Uri(route.Path(document), UriKind.Relative), Ct);
        var canRead = CanRead(actor.User, document);
        if (canRead)
        {
            Assert.True(response.StatusCode == HttpStatusCode.OK,
                $"{actor.Name} cannot read {document.Title} through {route.Name}: {response.StatusCode}.");
            if (route.Marker is not null)
                Assert.Contains(route.Marker, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
            else if (route.Bytes is not null)
                Assert.Equal(route.Bytes, await response.Content.ReadAsByteArrayAsync(Ct));
            else if (route.IsImage)
            {
                Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
                Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync(Ct));
            }
            else
                Assert.Fail($"No success assertion was defined for {route.Name}.");
            return;
        }

        using var missing = await actor.Client.GetAsync(new Uri(route.MissingPath(document), UriKind.Relative), Ct);
        Assert.True(missing.StatusCode == response.StatusCode,
            $"{actor.Name} sees a different status for {document.Title} than for a missing document through {route.Name}.");
        if (actor.User is null)
        {
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.StartsWith("/sign-in", response.Headers.Location?.PathAndQuery ?? "", StringComparison.Ordinal);
            return;
        }

        Assert.Equal(route.IsPage ? HttpStatusCode.OK : HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        var missingBody = await missing.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain(document.Title, body, StringComparison.Ordinal);
        Assert.DoesNotContain(document.Id.ToString(), body, StringComparison.Ordinal);
        if (route.IsPage)
        {
            var missingText = route.Name switch
            {
                "archive page" => new[] { "not found", "nicht gefunden" },
                "finished job page" => new[] { "no longer exists", "existiert nicht mehr" },
                _ => throw new InvalidOperationException($"No unavailable-page marker is defined for {route.Name}."),
            };
            Assert.Contains(missingText, marker =>
                body.Contains(marker, StringComparison.OrdinalIgnoreCase)
                && missingBody.Contains(marker, StringComparison.OrdinalIgnoreCase));
        }
    }

    static async Task<MatrixDocument> FileAsync(
        KennyWebFactory app, SignedInUser owner, string title, bool householdVisible, bool sharedOriginal)
    {
        var jobId = JobFolders.NewId();
        var now = DateTimeOffset.UtcNow;
        await app.Services.GetRequiredService<JobStore>().AddAsync(new Job
        {
            Id = jobId,
            User = owner.Username,
            Scanner = "Synthetic scanner",
            Preset = "page-by-page",
            State = JobState.Done,
            Pages = 1,
            ReviewedBy = owner.Username,
            Reviewed = now,
            Created = now,
            Updated = now,
        }, Ct);

        var folders = app.Services.GetRequiredService<JobFolders>();
        folders.Create(jobId);
        var jobPageBytes = FakePages.Jpeg(1, 150, "RGB24");
        var enhancedBytes = Encoding.UTF8.GetBytes($"synthetic-enhanced-{jobId}");
        var jobPdfBytes = Encoding.UTF8.GetBytes($"synthetic-job-pdf-{jobId}");
        await folders.WritePageAsync(jobId, 1, jobPageBytes, "image/jpeg", Ct);
        await folders.WriteAsync(jobId, JobFolders.EnhancedPage(1), enhancedBytes, Ct);
        await folders.WriteAsync(jobId, JobFolders.DocumentPdf, jobPdfBytes, Ct);

        var originalBytes = sharedOriginal
            ? Encoding.UTF8.GetBytes("synthetic-duplicate-original")
            : Encoding.UTF8.GetBytes($"synthetic-original-{jobId}");
        var archivePdfBytes = Encoding.UTF8.GetBytes($"synthetic-archive-pdf-{jobId}");
        var previewBytes = FakePages.Jpeg(1, 150, "RGB24");
        using var original = new MemoryStream(originalBytes);
        using var archivePdf = new MemoryStream(archivePdfBytes);
        using var preview = new MemoryStream(previewBytes);
        var writer = app.Services.GetRequiredService<DocumentWriter>();
        var id = await writer.FileAsync(new DocumentFiling(
            new("scan", jobId, 1),
            owner.Id,
            title,
            [new(1, 1, [new(PageTextEngine.Embedded, $"synthetic-text-{jobId}")])],
            [
                new(DocumentAssetKind.Original, "application/pdf", original, [new(1, 1)]),
                new(DocumentAssetKind.ArchivePdf, "application/pdf", archivePdf, [new(1, 1)]),
                new(DocumentAssetKind.Preview, "image/jpeg", preview, [new(1, 1)]),
            ])
        {
            HouseholdVisible = householdVisible,
            Summary = $"synthetic-summary-{jobId}",
            JobIds = [jobId],
        }, Ct);

        await app.Services.GetRequiredService<JobStore>().UpdateAsync(jobId, job => job.DocumentId = id, Ct);
        var details = Assert.IsType<DocumentDetails>(
            await app.Services.GetRequiredService<DocumentReader>().GetAsync(id, owner, Ct));
        return new MatrixDocument(
            id,
            owner.Id,
            householdVisible,
            title,
            $"synthetic-text-{jobId}",
            jobId,
            details.Assets.ToDictionary(asset => asset.Kind, asset => asset.Id),
            originalBytes,
            archivePdfBytes,
            previewBytes,
            jobPageBytes,
            enhancedBytes,
            jobPdfBytes);
    }

    static async Task SetVisibilityAsync(KennyWebFactory app, Guid documentId, bool householdVisible)
    {
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<KennyDb>>().CreateDbContextAsync(Ct);
        await db.Documents.Where(document => document.Id == documentId)
            .ExecuteUpdateAsync(set => set.SetProperty(document => document.HouseholdVisible, householdVisible), Ct);
    }

    static bool CanRead(SignedInUser? caller, MatrixDocument document) =>
        caller is not null && !document.IsTrashed && (caller.Id == document.OwnerId || document.HouseholdVisible);

    static async Task SignInAsync(HttpClient client, string username, string password)
    {
        var page = await client.GetStringAsync(new Uri("/sign-in", UriKind.Relative), Ct);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Field(page, "__RequestVerificationToken"),
            ["_handler"] = Field(page, "_handler"),
            ["Form.Username"] = username,
            ["Form.Password"] = password,
        });
        using var response = await client.PostAsync(new Uri("/sign-in", UriKind.Relative), form, Ct);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    static string Field(string html, string name)
    {
        var match = HiddenField().Matches(html).FirstOrDefault(m => m.Groups[1].Value == name);
        return WebUtility.HtmlDecode(match?.Groups[2].Value ?? throw new InvalidOperationException($"No field {name}."));
    }

    const string MissingJobId = "00000000000000000000000000000000";

    [GeneratedRegex("<input type=\"hidden\" name=\"([^\"]+)\" value=\"([^\"]*)\"")]
    private static partial Regex HiddenField();

    sealed record Actor(string Name, SignedInUser? User, HttpClient Client);

    sealed record MatrixDocument(
        Guid Id,
        int OwnerId,
        bool HouseholdVisible,
        string Title,
        string Text,
        string JobId,
        IReadOnlyDictionary<DocumentAssetKind, Guid> AssetIds,
        byte[] OriginalBytes,
        byte[] ArchivePdfBytes,
        byte[] PreviewBytes,
        byte[] JobPageBytes,
        byte[] EnhancedBytes,
        byte[] JobPdfBytes)
    {
        public bool IsTrashed { get; init; }
    }

    sealed record RouteProbe(
        string Name,
        Func<MatrixDocument, string> Path,
        Func<MatrixDocument, string> MissingPath,
        bool IsPage,
        string? Marker,
        byte[]? Bytes,
        bool IsImage = false);
}
