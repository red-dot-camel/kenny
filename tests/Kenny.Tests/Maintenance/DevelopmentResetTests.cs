using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Archive;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Jobs;
using Kenny.Core.Maintenance;
using Kenny.Core.Paperless;
using Kenny.Core.Research;
using Kenny.Core.Settings;
using Kenny.FakeScanner;
using Kenny.Tests.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kenny.Tests.Maintenance;

public sealed class DevelopmentResetTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reset_removes_documents_jobs_and_files_but_keeps_accounts_settings_and_spending()
    {
        using var fixture = new Fixture();
        var admin = await fixture.CreateUserAsync(true);
        var jobId = JobFolders.NewId();
        var folder = Path.Combine(fixture.Options.Jobs.Folder, jobId);
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "page-001.jpg"), "synthetic", Ct);
        int tagId;
        int fieldId;
        await using (var db = fixture.Database.CreateDbContext())
        {
            db.Jobs.Add(new Job { Id = jobId, User = "admin", Scanner = "fake", Preset = "fake" });
            var tag = new DocumentTag { Name = "Synthetic" };
            var defined = new DocumentTag { Name = "Synthetic rule", Rule = "Synthetische Regel." };
            var field = new DocumentField { Name = "Synthetic field", Kind = DocumentFieldKind.Text };
            db.AddRange(tag, defined, field);
            db.Settings.Add(new SettingRow { Key = "general", Json = "{}", ChangedBy = "admin", Changed = DateTimeOffset.UtcNow });
            db.Costs.Add(new Cost { Time = DateTimeOffset.UtcNow, MicroUsd = 100 });
            db.PaperlessImportJobs.Add(new PaperlessImportJob
            {
                OwnerId = admin.Id,
                SourceNamespace = "test",
                PlanSha256 = new string('a', 64)
            });
            db.ResearchWorkspaces.Add(new ResearchWorkspace { AccountId = admin.Id, StateJson = "{}" });
            db.CorrectionRules.Add(new CorrectionRule
            {
                OwnerId = admin.Id,
                Target = CorrectionRuleTarget.Title,
                Match = "before",
                Replacement = "after"
            });
            await db.SaveChangesAsync(Ct);
            tagId = tag.Id;
            fieldId = field.Id;
        }
        var blobs = new ArchiveBlobStore(fixture.Options.Archive.Folder);
        var writer = new DocumentWriter(fixture.Database, blobs, TimeProvider.System);
        using var original = new MemoryStream("synthetic original"u8.ToArray());
        using var preview = new MemoryStream(FakePages.Jpeg(1, 75, "RGB24"));
        var filing = new DocumentFiling(new("test", "1", 1), admin.Id, "Synthetic",
            [new(1, 1, [new(PageTextEngine.Tesseract, "Synthetic text")])],
            [
                new(DocumentAssetKind.Original, "application/pdf", original, [new(1, 1)]),
                new(DocumentAssetKind.Preview, "image/jpeg", preview, [new(1, 1)]),
            ])
        {
            TagIds = [tagId],
            Fields = [new(fieldId, Text: "Synthetic value")],
        };
        await writer.FileAsync(filing, Ct);
        var blob = Assert.Single(Directory.GetFiles(Path.Combine(fixture.Options.Archive.Folder, "originals")));
        var derivative = Assert.Single(Directory.GetFiles(Path.Combine(fixture.Options.Archive.Folder, "derivatives")));
        var thumbnails = new ArchiveThumbnails(blobs);
        await thumbnails.GetAsync(Path.GetFileName(derivative), Ct);
        var thumbnail = Assert.Single(Directory.GetFiles(Path.Combine(fixture.Options.Archive.Folder, "thumbnails-v1")));

        Assert.True(await fixture.Reset.ScheduleAsync(admin, "DELETE DOCUMENTS", Ct));
        Assert.True(fixture.Lifetime.Stopped);
        await using var lease = await DatabaseLease.AcquireAsync(fixture.Database.Connection, Ct);
        await fixture.Reset.CompletePendingAsync(lease, Ct);
        await fixture.Reset.CompletePendingAsync(lease, Ct);

        await using var result = fixture.Database.CreateDbContext();
        Assert.Empty(await result.Jobs.ToListAsync(Ct));
        Assert.Empty(await result.Documents.ToListAsync(Ct));
        Assert.Single(await result.Accounts.ToListAsync(Ct));
        Assert.True(await result.Settings.AnyAsync(s => s.Key == "general", Ct));
        Assert.Equal(100, (await result.Costs.SingleAsync(Ct)).MicroUsd);
        Assert.Single(await result.CorrectionRules.ToListAsync(Ct));
        Assert.Empty(await result.PaperlessImportJobs.ToListAsync(Ct));
        Assert.Empty(await result.ResearchWorkspaces.ToListAsync(Ct));
        Assert.Empty(await result.Set<DocumentField>().ToListAsync(Ct));
        // A tag definition is a setting; plain vocabulary goes with the documents.
        Assert.Equal("Synthetic rule", Assert.Single(await result.Set<DocumentTag>().ToListAsync(Ct)).Name);
        Assert.False(Directory.Exists(folder));
        Assert.False(File.Exists(blob));
        Assert.False(File.Exists(thumbnail));
    }

    [Fact]
    public async Task Reset_requires_development_an_active_admin_and_exact_confirmation()
    {
        using var fixture = new Fixture();
        var admin = await fixture.CreateUserAsync(true);
        var user = (await fixture.Accounts.CreateAsync("reader", null, "synthetic-password-2", false, admin.Id, Ct)).Account;
        Assert.NotNull(user);
        Assert.False(await fixture.Reset.ScheduleAsync(user, "DELETE DOCUMENTS", Ct));
        Assert.False(await fixture.Reset.ScheduleAsync(admin, "delete documents", Ct));
        Assert.False(await fixture.Reset.ScheduleAsync(admin with { SecurityStamp = "stale" }, "DELETE DOCUMENTS", Ct));
        fixture.Environment.EnvironmentName = "Production";
        Assert.False(await fixture.Reset.ScheduleAsync(admin, "DELETE DOCUMENTS", Ct));
        Assert.False(fixture.Lifetime.Stopped);
        await using var db = fixture.Database.CreateDbContext();
        Assert.Empty(await db.Settings.ToListAsync(Ct));
    }

    [Fact]
    public async Task Another_kenny_process_blocks_the_reset_without_deleting_anything()
    {
        using var fixture = new Fixture();
        var admin = await fixture.CreateUserAsync(true);
        var folder = Path.Combine(fixture.Options.Jobs.Folder, JobFolders.NewId());
        Directory.CreateDirectory(folder);
        Assert.True(await fixture.Reset.ScheduleAsync(admin, "DELETE DOCUMENTS", Ct));
        await using var first = await DatabaseLease.AcquireAsync(fixture.Database.Connection, Ct);
        await using var other = await DatabaseLease.AcquireAsync(fixture.Database.Connection, Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Reset.CompletePendingAsync(first, Ct));
        Assert.True(Directory.Exists(folder));
        await other.DisposeAsync();
        await fixture.Reset.CompletePendingAsync(first, Ct);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task Unexpected_storage_entries_block_the_reset_before_any_deletion()
    {
        using var fixture = new Fixture();
        var admin = await fixture.CreateUserAsync(true);
        var folder = Path.Combine(fixture.Options.Jobs.Folder, JobFolders.NewId());
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(fixture.Options.Archive.Folder);
        await File.WriteAllTextAsync(Path.Combine(fixture.Options.Archive.Folder, "unexpected"), "synthetic", Ct);
        Assert.True(await fixture.Reset.ScheduleAsync(admin, "DELETE DOCUMENTS", Ct));
        await using var lease = await DatabaseLease.AcquireAsync(fixture.Database.Connection, Ct);

        await Assert.ThrowsAsync<IOException>(() => fixture.Reset.CompletePendingAsync(lease, Ct));
        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public async Task Protected_paths_and_changed_storage_prevent_a_reset()
    {
        using var fixture = new Fixture();
        var admin = await fixture.CreateUserAsync(true);
        var context = fixture.Options.Context.File;
        fixture.Options.Context.File = Path.Combine(fixture.Options.Jobs.Folder, JobFolders.NewId(), "context.json");
        Assert.False(await fixture.Reset.ScheduleAsync(admin, "DELETE DOCUMENTS", Ct));
        Assert.False(fixture.Lifetime.Stopped);
        fixture.Options.Context.File = context;
        Assert.True(await fixture.Reset.ScheduleAsync(admin, "DELETE DOCUMENTS", Ct));
        fixture.Options.Jobs.Folder = Path.Combine(fixture.Options.Jobs.Folder, "different");
        await using var lease = await DatabaseLease.AcquireAsync(fixture.Database.Connection, Ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Reset.CompletePendingAsync(lease, Ct));
    }

    [Fact]
    public async Task A_link_inside_a_job_refuses_the_reset_without_touching_its_target()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "This test requires Unix symbolic links.");
        using var fixture = new Fixture();
        using var outside = new TempFolder();
        var admin = await fixture.CreateUserAsync(true);
        var folder = Path.Combine(fixture.Options.Jobs.Folder, JobFolders.NewId());
        Directory.CreateDirectory(folder);
        var target = Path.Combine(outside.Path, "synthetic");
        await File.WriteAllTextAsync(target, "synthetic", Ct);
        File.CreateSymbolicLink(Path.Combine(folder, "link"), target);
        Assert.True(await fixture.Reset.ScheduleAsync(admin, "DELETE DOCUMENTS", Ct));
        await using var lease = await DatabaseLease.AcquireAsync(fixture.Database.Connection, Ct);

        await Assert.ThrowsAsync<IOException>(() => fixture.Reset.CompletePendingAsync(lease, Ct));
        Assert.True(File.Exists(target));
        Assert.True(Directory.Exists(folder));
    }

    sealed class Fixture : IDisposable
    {
        readonly TempFolder _folder = new();

        public Fixture()
        {
            Database = PostgresFixture.Instance.CreateDatabase();
            Options = new KennyOptions();
            Options.Jobs.Folder = Path.Combine(_folder.Path, "jobs");
            Options.Archive.Folder = Path.Combine(_folder.Path, "archive");
            Options.SignIn.KeyFolder = Path.Combine(_folder.Path, "keys");
            Options.Context.File = Path.Combine(_folder.Path, "context.json");
            Accounts = new AccountService(Database, TimeProvider.System, NullLogger<AccountService>.Instance);
            Reset = new DevelopmentReset(Environment, Lifetime, Database, Microsoft.Extensions.Options.Options.Create(Options),
                Microsoft.Extensions.Options.Options.Create(new DevPaperlessImportOptions()), Database.Connection,
                Accounts, TimeProvider.System, NullLogger<DevelopmentReset>.Instance);
        }

        public TestDatabase Database { get; }
        public KennyOptions Options { get; }
        public AccountService Accounts { get; }
        public TestEnvironment Environment { get; } = new();
        public TestLifetime Lifetime { get; } = new();
        public DevelopmentReset Reset { get; }

        public async Task<SignedInUser> CreateUserAsync(bool admin)
        {
            var user = (await Accounts.CreateAsync("admin", null, "synthetic-password-1", admin, null, Ct)).Account;
            Assert.NotNull(user);
            return user;
        }

        public void Dispose()
        {
            Database.Dispose();
            _folder.Dispose();
        }
    }

    sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Kenny.Tests";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    sealed class TestLifetime : IHostApplicationLifetime
    {
        public bool Stopped { get; private set; }
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() => Stopped = true;
    }
}
