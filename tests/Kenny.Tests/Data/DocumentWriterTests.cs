using System.Security.Cryptography;
using Kenny.Core.Access;
using Kenny.Core.Archive;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Kenny.Tests.Data;

public sealed class DocumentWriterTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static ReadOnlySpan<byte> Original => "Synthetic original"u8;
    static ReadOnlySpan<byte> Derivative => "Synthetic archive PDF"u8;

    [Fact]
    public async Task Replays_preserve_the_first_filing_and_identical_bytes_do_not_merge_source_parts()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        using var folder = new TempFolder();
        var blobs = new ArchiveBlobStore(folder.Path);
        var owner = await AddOwnerAsync(database);
        var tag = new DocumentTag { Name = "Synthetic tag" };
        var field = new DocumentField { Name = "Synthetic amount", Kind = DocumentFieldKind.Money };
        await using (var db = database.CreateDbContext())
        {
            db.AddRange(tag, field);
            await db.SaveChangesAsync(Ct);
        }

        var time = new FixedTime(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.FromHours(1)));
        var filedAt = time.GetUtcNow();
        var writer = new DocumentWriter(database, blobs, time);
        using var input = new MemoryStream(Original.ToArray());
        using var pdf = new MemoryStream(Derivative.ToArray());
        var initial = Filing(owner.Id, input);
        var filing = initial with
        {
            Assets = [initial.Assets[0], new(DocumentAssetKind.ArchivePdf, "application/pdf", pdf, [new(1, 2)])],
            TagIds = [tag.Id],
            Fields = [new(field.Id, Number: 12.35m, Currency: "EUR")],
        };
        var id = await writer.FileAsync(filing, Ct);

        time.Now = time.Now.AddMinutes(1);
        Assert.Equal(id, await writer.FileAsync(filing with { Title = "Not an update", Assets = [] }, Ct));
        var reader = new DocumentReader(database);
        var read = Assert.IsType<DocumentDetails>(await reader.GetAsync(id, owner, Ct));
        Assert.Equal(filing.Title, read.Title);
        Assert.Equal(filedAt, read.FiledAt);
        Assert.Equal(tag.Id, Assert.Single(read.Tags).Id);
        Assert.Equal(12.35m, Assert.Single(read.Fields).Number);
        Assert.Empty(read.Pages[0].Texts);
        Assert.Equal(PageTextEngine.Tesseract, Assert.Single(read.Pages[1].Texts).Engine);
        var original = read.Assets.Single(a => a.Kind == DocumentAssetKind.Original);
        Assert.Equal([new(read.Pages[0].Id, 1), new(read.Pages[1].Id, 2)], original.Pages);
        Assert.Equal(Original.ToArray(), await ReadBytesAsync(await blobs.OpenOriginalAsync(original.Sha256, Ct)));
        var derivative = read.Assets.Single(a => a.Kind == DocumentAssetKind.ArchivePdf);
        Assert.Equal(new DocumentDetails.AssetPage(read.Pages[1].Id, 1), Assert.Single(derivative.Pages));
        Assert.Equal(Derivative.ToArray(), await ReadBytesAsync(await blobs.OpenDerivativeAsync(derivative.Sha256, Ct)));

        var ids = new HashSet<Guid> { id };
        foreach (var source in new[]
        {
            filing.Source with { Part = 2 },
            filing.Source with { Namespace = "synthetic-import" },
            filing.Source with { ItemId = "item-2" },
        })
        {
            using var sameBytes = new MemoryStream(Original.ToArray());
            Assert.True(ids.Add(await writer.FileAsync(Filing(owner.Id, sameBytes) with { Source = source }, Ct)));
        }
        await using var verify = database.CreateDbContext();
        Assert.Equal(4, await verify.Documents.CountAsync(Ct));
        Assert.Equal(original.Sha256, Assert.Single(await verify.Set<DocumentAsset>()
            .Where(a => a.Kind == DocumentAssetKind.Original).Select(a => a.Sha256).Distinct().ToListAsync(Ct)));
        Assert.Single(Directory.GetFiles(Path.Combine(folder.Path, "originals")));
    }

    [Fact]
    public async Task Concurrent_first_attempts_return_the_same_committed_document()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        using var folder = new TempFolder();
        var blobs = new ArchiveBlobStore(folder.Path);
        var owner = await AddOwnerAsync(database);
        var factory = new InterceptedFactory(database.Connection, new ConcurrentSaves());
        var first = new DocumentWriter(factory, blobs, TimeProvider.System);
        var second = new DocumentWriter(factory, new ArchiveBlobStore(folder.Path), TimeProvider.System);
        using var input = new MemoryStream(Original.ToArray());
        using var competingInput = new MemoryStream("Synthetic competing original"u8.ToArray());
        var ids = await Task.WhenAll(first.FileAsync(Filing(owner.Id, input), Ct),
            second.FileAsync(Filing(owner.Id, competingInput) with { Title = "Competing title" }, Ct));

        Assert.Equal(ids[0], ids[1]);
        var read = Assert.IsType<DocumentDetails>(await new DocumentReader(database).GetAsync(ids[0], owner, Ct));
        var asset = Assert.Single(read.Assets);
        var bytes = await ReadBytesAsync(await blobs.OpenOriginalAsync(asset.Sha256, Ct));
        Assert.Equal(read.Title == "Competing title" ? "Synthetic competing original"u8.ToArray() : Original.ToArray(), bytes);
        await using var db = database.CreateDbContext();
        Assert.Equal(1, await db.Documents.CountAsync(Ct));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Filing_waits_for_a_lock_on_its_associated_job(bool scanSource)
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        using var folder = new TempFolder();
        var owner = await AddOwnerAsync(database);
        var jobId = JobFolders.NewId();
        await using (var setup = database.CreateDbContext())
        {
            setup.Jobs.Add(new Job
            {
                Id = jobId,
                User = "synthetic",
                Scanner = "synthetic",
                Preset = "synthetic",
                Created = DateTimeOffset.UtcNow,
                Updated = DateTimeOffset.UtcNow,
            });
            await setup.SaveChangesAsync(Ct);
        }
        await using var db = database.CreateDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        await db.Jobs.FromSql($"SELECT * FROM jobs WHERE id = {jobId} FOR UPDATE").ToListAsync(Ct);
        using var input = new MemoryStream(Original.ToArray());
        var filing = Filing(owner.Id, input) with
        {
            Source = scanSource ? new("scan", jobId, 1) : new("synthetic-import", "item", 1),
            JobIds = scanSource ? [] : [jobId],
        };
        var pending = new DocumentWriter(database, new ArchiveBlobStore(folder.Path), TimeProvider.System).FileAsync(filing, Ct);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        await using var observer = database.CreateDbContext();
        while (!await observer.Database.SqlQueryRaw<bool>("""
            SELECT EXISTS (
                SELECT 1 FROM pg_stat_activity
                WHERE datname = current_database() AND wait_event_type = 'Lock'
                    AND query LIKE '%FROM jobs%' AND query LIKE '%FOR UPDATE%'
            ) AS "Value"
            """).SingleAsync(Ct))
        {
            Assert.False(pending.IsCompleted, "Filing completed before the job lock was released.");
            Assert.True(DateTime.UtcNow < deadline, "Filing did not wait for the job lock.");
            await Task.Delay(20, Ct);
        }
        await transaction.CommitAsync(Ct);
        Assert.NotEqual(Guid.Empty, await pending.WaitAsync(TimeSpan.FromSeconds(10), Ct));
    }

    [Fact]
    public async Task A_new_filing_without_an_original_is_refused()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        using var folder = new TempFolder();
        var owner = await AddOwnerAsync(database);
        var writer = new DocumentWriter(database, new ArchiveBlobStore(folder.Path), TimeProvider.System);
        using var input = new MemoryStream(Derivative.ToArray());
        var filing = Filing(owner.Id, input) with { Assets = [new(DocumentAssetKind.Preview, "image/jpeg", input, [])] };
        await Assert.ThrowsAsync<ArgumentException>("filing", () => writer.FileAsync(filing, Ct));
        await using var db = database.CreateDbContext();
        Assert.Equal(0, await db.Documents.CountAsync(Ct));
    }

    [Fact]
    public async Task Failure_to_store_one_of_several_originals_does_not_publish_a_document()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        using var folder = new TempFolder();
        var owner = await AddOwnerAsync(database);
        var writer = new DocumentWriter(database, new ArchiveBlobStore(folder.Path), TimeProvider.System);
        using var input = new MemoryStream(Original.ToArray());
        var missing = new MemoryStream();
        await missing.DisposeAsync();
        var filing = Filing(owner.Id, input);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => writer.FileAsync(filing with
        {
            Assets = [filing.Assets[0], new(DocumentAssetKind.Original, "application/pdf", missing, [])],
        }, Ct));
        Assert.Single(Directory.GetFiles(Path.Combine(folder.Path, "originals")));
        await using var db = database.CreateDbContext();
        Assert.Equal(0, await db.Documents.CountAsync(Ct));
    }

    [Fact]
    public async Task Interruption_after_blob_publication_and_database_save_is_invisible_and_retryable()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        using var folder = new TempFolder();
        var blobs = new ArchiveBlobStore(folder.Path);
        var owner = await AddOwnerAsync(database);
        var reader = new DocumentReader(database);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Original));
        var interruptedId = Guid.Empty;
        var factory = new InterceptedFactory(database.Connection, new InterruptedSave(async (context, token) =>
        {
            interruptedId = Assert.Single(context.ChangeTracker.Entries<Document>()).Entity.Id;
            Assert.Equal(Original.ToArray(), await ReadBytesAsync(await blobs.OpenOriginalAsync(hash, token)));
            Assert.Null(await reader.GetAsync(interruptedId, owner, token));
            throw new IOException("Synthetic interruption before commit.");
        }));
        using var input = new MemoryStream(Original.ToArray());
        var writer = new DocumentWriter(factory, blobs, TimeProvider.System);
        await Assert.ThrowsAsync<IOException>(() => writer.FileAsync(Filing(owner.Id, input), Ct));
        Assert.NotEqual(Guid.Empty, interruptedId);
        Assert.Null(await reader.GetAsync(interruptedId, owner, Ct));
        await using var verify = database.CreateDbContext();
        Assert.Equal(0, await verify.Documents.CountAsync(Ct));
        Assert.Equal(0, await verify.Set<DocumentAsset>().CountAsync(Ct));

        var restartedStore = new ArchiveBlobStore(folder.Path);
        var restartedWriter = new DocumentWriter(database, restartedStore, TimeProvider.System);
        using var retry = new MemoryStream(Original.ToArray());
        var id = await restartedWriter.FileAsync(Filing(owner.Id, retry), Ct);
        var read = Assert.IsType<DocumentDetails>(await reader.GetAsync(id, owner, Ct));
        Assert.Equal(hash, Assert.Single(read.Assets).Sha256);
        Assert.Equal(Original.ToArray(), await ReadBytesAsync(await restartedStore.OpenOriginalAsync(hash, Ct)));
        Assert.Single(Directory.GetFiles(Path.Combine(folder.Path, "originals")));
        Assert.Equal(1, await verify.Documents.CountAsync(Ct));
    }

    [Fact]
    public async Task Disk_full_while_storing_files_no_document_and_retry_after_freeing_space_succeeds()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        using var folder = new TempFolder();
        var owner = await AddOwnerAsync(database);
        var full = new ArchiveBlobStore(folder.Path) { FlushDirectory = _ => throw new IOException("Synthetic disk full.", 28) };
        using var input = new MemoryStream(Original.ToArray());

        var failure = await Assert.ThrowsAsync<IOException>(
            () => new DocumentWriter(database, full, TimeProvider.System).FileAsync(Filing(owner.Id, input), Ct));

        Assert.True(Kenny.Core.Transfer.TransferFolder.IsDiskFull(failure));
        await using var verify = database.CreateDbContext();
        Assert.Equal(0, await verify.Documents.CountAsync(Ct));
        Assert.Equal(0, await verify.Set<DocumentAsset>().CountAsync(Ct));

        // Recovery action: free disk space and file the same review again.
        using var retry = new MemoryStream(Original.ToArray());
        var id = await new DocumentWriter(database, new ArchiveBlobStore(folder.Path), TimeProvider.System)
            .FileAsync(Filing(owner.Id, retry), Ct);
        Assert.NotNull(await new DocumentReader(database).GetAsync(id, owner, Ct));
        Assert.Equal(1, await verify.Documents.CountAsync(Ct));
    }

    [Fact]
    public async Task Database_loss_before_commit_leaves_no_document_and_retry_succeeds()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        using var folder = new TempFolder();
        var owner = await AddOwnerAsync(database);
        var lost = new LostConnection { BeforeSave = true };
        var writer = new DocumentWriter(new InterceptedFactory(database.Connection, lost), new ArchiveBlobStore(folder.Path), TimeProvider.System);
        using var input = new MemoryStream(Original.ToArray());

        await Assert.ThrowsAsync<Npgsql.NpgsqlException>(() => writer.FileAsync(Filing(owner.Id, input), Ct));

        await using var verify = database.CreateDbContext();
        Assert.Equal(0, await verify.Documents.CountAsync(Ct));
        Assert.Equal(0, await verify.Set<DocumentAsset>().CountAsync(Ct));

        using var retry = new MemoryStream(Original.ToArray());
        await writer.FileAsync(Filing(owner.Id, retry), Ct);
        Assert.Equal(1, await verify.Documents.CountAsync(Ct));
    }

    [Fact]
    public async Task Lost_commit_confirmation_repeats_filing_without_a_second_document()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        using var folder = new TempFolder();
        var owner = await AddOwnerAsync(database);
        var lost = new LostConnection { AfterCommit = true };
        var writer = new DocumentWriter(new InterceptedFactory(database.Connection, lost), new ArchiveBlobStore(folder.Path), TimeProvider.System);
        using var input = new MemoryStream(Original.ToArray());

        await Assert.ThrowsAsync<Npgsql.NpgsqlException>(() => writer.FileAsync(Filing(owner.Id, input), Ct));
        await using var verify = database.CreateDbContext();
        Assert.Equal(1, await verify.Documents.CountAsync(Ct));

        using var retry = new MemoryStream(Original.ToArray());
        var id = await writer.FileAsync(Filing(owner.Id, retry), Ct);
        Assert.Equal(await verify.Documents.Select(d => d.Id).SingleAsync(Ct), id);
        Assert.Equal(1, await verify.Documents.CountAsync(Ct));
        Assert.Equal(1, await verify.Set<DocumentAsset>().CountAsync(Ct));
    }

    sealed class LostConnection : SaveChangesInterceptor, IDbTransactionInterceptor
    {
        public bool BeforeSave { get; set; }
        public bool AfterCommit { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!BeforeSave)
                return ValueTask.FromResult(result);
            BeforeSave = false;
            throw new Npgsql.NpgsqlException("The connection broke.");
        }

        Task IDbTransactionInterceptor.TransactionCommittedAsync(System.Data.Common.DbTransaction transaction,
            TransactionEndEventData eventData, CancellationToken cancellationToken)
        {
            if (!AfterCommit)
                return Task.CompletedTask;
            AfterCommit = false;
            throw new Npgsql.NpgsqlException("The connection broke.");
        }
    }

    static DocumentFiling Filing(int owner, Stream original) =>
        new(new("synthetic-scan", "item-1", 1), owner, "Synthetic filing",
            [new(1, 3, []), new(2, 4, [new(PageTextEngine.Tesseract, "Synthetic text")])],
            [new(DocumentAssetKind.Original, "application/pdf", original, [new(1, 1), new(2, 2)])]);

    static async Task<SignedInUser> AddOwnerAsync(TestDatabase database)
    {
        await using var db = database.CreateDbContext();
        var owner = new Account { Username = "writer-test", NormalizedUsername = "WRITER-TEST", SecurityStamp = "synthetic" };
        db.Accounts.Add(owner);
        await db.SaveChangesAsync(Ct);
        return new SignedInUser(owner.Id, owner.Username, owner.DisplayName, owner.IsAdmin, owner.SecurityStamp);
    }

    static async Task<byte[]> ReadBytesAsync(Stream stream)
    {
        await using (stream)
        {
            using var bytes = new MemoryStream();
            await stream.CopyToAsync(bytes, Ct);
            return bytes.ToArray();
        }
    }

    sealed class InterceptedFactory(DatabaseConnection connection, IInterceptor interceptor) : IDbContextFactory<KennyDb>
    {
        public KennyDb CreateDbContext()
        {
            var builder = new DbContextOptionsBuilder<KennyDb>();
            KennyDb.Configure(builder, connection.ConnectionString);
            builder.AddInterceptors(interceptor);
            return new KennyDb(builder.Options);
        }
    }

    sealed class ConcurrentSaves : SaveChangesInterceptor
    {
        readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int _arrivals;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _arrivals) == 2)
                _ready.SetResult();
            await _ready.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            return result;
        }
    }

    sealed class InterruptedSave(Func<DbContext, CancellationToken, Task> interrupt) : SaveChangesInterceptor
    {
        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            await interrupt(Assert.IsType<KennyDb>(eventData.Context), cancellationToken);
            return result;
        }
    }
}
