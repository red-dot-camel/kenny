using System.Security.Cryptography;
using Kenny.Core.Access;
using Kenny.Core.Archive;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Jobs;
using Kenny.Core.Maintenance;
using Kenny.FakeScanner;
using Kenny.Tests.Data;
using Kenny.Tests.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kenny.Tests.Maintenance;

public sealed class ArchiveIntegrityCheckTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_check_distinguishes_missing_pages_missing_originals_digest_mismatches_and_orphans()
    {
        await using var fixture = new Fixture();
        var admin = await fixture.CreateUserAsync("admin", true);
        var missingOriginalBytes = "synthetic missing original"u8.ToArray();
        var missingOriginal = await fixture.FileAsync(admin, "missing-original", missingOriginalBytes);
        var mismatchedAsset = await fixture.FileAsync(admin, "mismatched-preview", "synthetic available original"u8.ToArray());
        var derivative = await fixture.PreviewDigestAsync(mismatchedAsset);
        var jobOriginal = await fixture.StoreOriginalAsync("synthetic job original"u8.ToArray());
        var missingPageJob = await fixture.AddJobAsync(
            JobState.Done, pages: 2, originalSha256: jobOriginal, storeFirstPage: false);
        var orphan = await fixture.StoreOriginalAsync("synthetic orphan original"u8.ToArray());
        var orphanJobFolder = JobFolders.NewId();
        fixture.Folders.Create(orphanJobFolder);

        File.Delete(fixture.Original(Sha256(missingOriginalBytes)));
        var mismatchedBytes = "synthetic damaged preview"u8.ToArray();
        await File.WriteAllBytesAsync(fixture.Derivative(derivative), mismatchedBytes, Ct);

        var result = Assert.IsType<ArchiveIntegrityCheck.Result>(await fixture.Check.CheckAsync(admin, Ct));

        Assert.Equal(ArchiveIntegrityCheck.Status.Completed, result.Status);
        Assert.Contains(result.Findings, finding =>
            finding.Kind == ArchiveIntegrityCheck.FindingKind.MissingJobPage
            && finding.ReferenceId == missingPageJob
            && finding.Count == 2);
        Assert.Contains(result.Findings, finding =>
            finding.Kind == ArchiveIntegrityCheck.FindingKind.MissingOriginal
            && finding.ReferenceId == missingOriginal.ToString()
            && finding.AssetKind == DocumentAssetKind.Original);
        Assert.Contains(result.Findings, finding =>
            finding.Kind == ArchiveIntegrityCheck.FindingKind.DigestMismatch
            && finding.ReferenceId == mismatchedAsset.ToString()
            && finding.AssetKind == DocumentAssetKind.Preview);
        Assert.Contains(result.Findings, finding =>
            finding.Kind == ArchiveIntegrityCheck.FindingKind.UnreferencedOriginal
            && finding.ReferenceId == orphan);
        Assert.Contains(result.Findings, finding =>
            finding.Kind == ArchiveIntegrityCheck.FindingKind.UnreferencedJobFolder
            && finding.ReferenceId == orphanJobFolder);
        Assert.Equal(mismatchedBytes, await File.ReadAllBytesAsync(fixture.Derivative(derivative), Ct));
        Assert.True(File.Exists(fixture.Original(orphan)));
        Assert.False(File.Exists(fixture.JobPage(missingPageJob, 1)));
        Assert.False(File.Exists(fixture.JobPage(missingPageJob, 2)));
        Assert.True(Directory.Exists(fixture.JobFolder(orphanJobFolder)));
    }

    [Fact]
    public async Task A_healthy_collection_ignores_pending_removals_tombstones_and_thumbnail_cache()
    {
        await using var fixture = new Fixture();
        var admin = await fixture.CreateUserAsync("admin", true);
        var source = "synthetic healthy original"u8.ToArray();
        var document = await fixture.FileAsync(admin, "healthy", source);
        var digest = await fixture.StoreOriginalAsync(source);
        var job = await fixture.AddJobAsync(JobState.Done, pages: 1, originalSha256: digest);
        var pendingDigest = await fixture.StoreOriginalAsync("synthetic pending removal"u8.ToArray());
        var pendingJobFolder = JobFolders.NewId();
        fixture.Folders.Create(pendingJobFolder);
        var thumbnailFolder = Path.Combine(fixture.Options.Archive.Folder, "thumbnails-v1");
        Directory.CreateDirectory(thumbnailFolder);
        await File.WriteAllTextAsync(Path.Combine(thumbnailFolder, new string('a', 64)), "synthetic thumbnail", Ct);
        await using (var db = fixture.Database.CreateDbContext())
        {
            db.PendingRemovals.AddRange(
                new PendingRemoval { Kind = PendingRemovalKind.Original, Key = pendingDigest },
                new PendingRemoval { Kind = PendingRemovalKind.JobFolder, Key = pendingJobFolder });
            db.DeletedDocumentSources.Add(new DeletedDocumentSource
            {
                Source = "synthetic",
                SourceItemId = "collected-source",
                SourcePart = 1,
                DeletedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
        }

        var beforeFiles = Directory.GetFiles(fixture.Options.Archive.Folder, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).ToArray();
        var result = Assert.IsType<ArchiveIntegrityCheck.Result>(await fixture.Check.CheckAsync(admin, Ct));

        Assert.Equal(ArchiveIntegrityCheck.Status.Completed, result.Status);
        Assert.Empty(result.Findings);
        Assert.Equal(beforeFiles, Directory.GetFiles(fixture.Options.Archive.Folder, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).ToArray());
        Assert.True(File.Exists(fixture.Original(pendingDigest)));
        Assert.True(Directory.Exists(fixture.JobFolder(pendingJobFolder)));
        await using var after = fixture.Database.CreateDbContext();
        Assert.True(await after.Documents.AnyAsync(item => item.Id == document, Ct));
        Assert.True(await after.Jobs.AnyAsync(item => item.Id == job, Ct));
        Assert.Equal(2, await after.PendingRemovals.CountAsync(Ct));
        Assert.Equal(1, await after.DeletedDocumentSources.CountAsync(Ct));
    }

    [Fact]
    public async Task Non_admins_cannot_run_the_check_and_active_work_returns_busy()
    {
        await using var fixture = new Fixture();
        var admin = await fixture.CreateUserAsync("admin", true);
        var user = await fixture.CreateUserAsync("user", false);

        Assert.Null(await fixture.Check.CheckAsync(user, Ct));
        using (Assert.IsAssignableFrom<IDisposable>(fixture.Gate.TryEnter()))
        {
            var result = Assert.IsType<ArchiveIntegrityCheck.Result>(await fixture.Check.CheckAsync(admin, Ct));
            Assert.Equal(ArchiveIntegrityCheck.Status.Busy, result.Status);
            Assert.Empty(result.Findings);
        }
    }

    [Fact]
    public async Task A_pending_page_publication_is_reported_without_recovery_or_a_false_missing_page()
    {
        await using var fixture = new Fixture();
        var admin = await fixture.CreateUserAsync("admin", true);
        var job = await fixture.AddJobAsync(JobState.Review, pages: 2);
        var stagedName = $".tmp-{Guid.NewGuid():N}";
        await File.WriteAllTextAsync(Path.Combine(fixture.JobFolder(job), stagedName), "synthetic staged page", Ct);
        await File.WriteAllTextAsync(Path.Combine(fixture.JobFolder(job), ".page-pending"),
            $"page-002.jpg\n{stagedName}", Ct);

        var result = Assert.IsType<ArchiveIntegrityCheck.Result>(await fixture.Check.CheckAsync(admin, Ct));

        Assert.Equal(ArchiveIntegrityCheck.Status.Completed, result.Status);
        Assert.Contains(result.Findings, finding =>
            finding.Kind == ArchiveIntegrityCheck.FindingKind.PendingPagePublication
            && finding.ReferenceId == job);
        Assert.DoesNotContain(result.Findings, finding =>
            finding.Kind == ArchiveIntegrityCheck.FindingKind.MissingJobPage
            && finding.ReferenceId == job);
        Assert.True(File.Exists(Path.Combine(fixture.JobFolder(job), ".page-pending")));
        Assert.True(File.Exists(Path.Combine(fixture.JobFolder(job), stagedName)));
    }

    static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    sealed class Fixture : IAsyncDisposable
    {
        readonly TempFolder _folder = new();
        readonly KennyWebFactory _app;

        public Fixture()
        {
            Database = PostgresFixture.Instance.CreateDatabase();
            var settings = Database.Settings.ToDictionary(pair => pair.Key, pair => (string?)pair.Value);
            settings["Kenny:Jobs:Folder"] = Path.Combine(_folder.Path, "jobs");
            settings["Kenny:Archive:Folder"] = Path.Combine(_folder.Path, "archive");
            settings["Kenny:Mistral:KeyFile"] = Path.Combine(_folder.Path, "missing-mistral-key");
            settings["Kenny:SignIn:KeyFolder"] = Path.Combine(_folder.Path, "keys");
            var context = Path.Combine(_folder.Path, "context.json");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "examples", "context.example.json"), context);
            settings["Kenny:Context:File"] = context;
            _app = new KennyWebFactory(settings, environment: "Production");
            var services = _app.Services;
            Options = services.GetRequiredService<IOptions<KennyOptions>>().Value;
            Accounts = services.GetRequiredService<AccountService>();
            Check = services.GetRequiredService<ArchiveIntegrityCheck>();
            Gate = services.GetRequiredService<OperationGate>();
            Blobs = services.GetRequiredService<ArchiveBlobStore>();
            Folders = services.GetRequiredService<JobFolders>();
            Writer = new DocumentWriter(Database, Blobs, TimeProvider.System);
        }

        public TestDatabase Database { get; }
        public KennyOptions Options { get; }
        public AccountService Accounts { get; }
        public ArchiveIntegrityCheck Check { get; }
        public OperationGate Gate { get; }
        public ArchiveBlobStore Blobs { get; }
        public JobFolders Folders { get; }
        public DocumentWriter Writer { get; }

        public string Original(string digest) => Path.Combine(Options.Archive.Folder, "originals", digest);
        public string Derivative(string digest) => Path.Combine(Options.Archive.Folder, "derivatives", digest);
        public string JobFolder(string id) => Path.Combine(Options.Jobs.Folder, id);
        public string JobPage(string id, int page) => Path.Combine(JobFolder(id), $"page-{page:000}.jpg");

        public async Task<SignedInUser> CreateUserAsync(string username, bool admin)
        {
            var user = (await Accounts.CreateAsync(username, null, "synthetic-password-1", admin, null, Ct)).Account;
            Assert.NotNull(user);
            return user;
        }

        public async Task<Guid> FileAsync(SignedInUser owner, string sourceId, byte[] original)
        {
            using var originalStream = new MemoryStream(original, writable: false);
            using var preview = new MemoryStream(FakePages.Jpeg(1, 75, "RGB24"), writable: false);
            return await Writer.FileAsync(new DocumentFiling(new("synthetic-integrity", sourceId, 1),
                owner.Id, "Synthetic", [new(1, 1, [new(PageTextEngine.Tesseract, "Synthetic text")])],
                [
                    new(DocumentAssetKind.Original, "application/pdf", originalStream, [new(1, 1)]),
                    new(DocumentAssetKind.Preview, "image/jpeg", preview, [new(1, 1)]),
                ]), Ct);
        }

        public async Task<string> StoreOriginalAsync(byte[] bytes)
        {
            using var source = new MemoryStream(bytes, writable: false);
            return await Blobs.StoreOriginalAsync(source, Ct);
        }

        public async Task<string> PreviewDigestAsync(Guid documentId)
        {
            await using var db = Database.CreateDbContext();
            return await db.Set<DocumentAsset>()
                .Where(asset => asset.DocumentId == documentId && asset.Kind == DocumentAssetKind.Preview)
                .Select(asset => asset.Sha256).SingleAsync(Ct);
        }

        public async Task<string> AddJobAsync(
            JobState state, int pages, string? originalSha256 = null, bool storeFirstPage = true)
        {
            var id = JobFolders.NewId();
            Folders.Create(id);
            if (storeFirstPage)
                await Folders.WritePageAsync(id, 1, "synthetic page"u8.ToArray(), "image/jpeg", Ct);
            await using var db = Database.CreateDbContext();
            db.Jobs.Add(new Job
            {
                Id = id,
                User = "admin",
                Scanner = "synthetic",
                Preset = "synthetic",
                State = state,
                Pages = pages,
                OriginalSha256 = originalSha256,
                Created = DateTimeOffset.UtcNow,
                Updated = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
            return id;
        }

        public async ValueTask DisposeAsync()
        {
            await _app.DisposeAsync();
            Database.Dispose();
            _folder.Dispose();
        }
    }
}
