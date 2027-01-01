using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Jobs;
using Kenny.Core.Settings;
using Kenny.Web.Access;
using Kenny.Web.Health;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Kenny.Tests.Data;

public sealed class DatabaseTests
{
    static readonly DateTimeOffset Noon = new(2026, 12, 20, 12, 34, 56, 789, TimeSpan.Zero);
    static readonly DatabaseTimings Short = new() { StartupWait = TimeSpan.FromMilliseconds(300), RetryDelay = TimeSpan.FromMilliseconds(50) };

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrations_apply_to_an_empty_database()
    {
        using var database = PostgresFixture.Instance.CreateDatabase(empty: true);

        var result = await Startup(database.Connection, database).RunAsync(Ct);

        Assert.Equal(DatabaseStartResult.Ready, result);
        await using var db = database.CreateDbContext();
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync(Ct));
        Assert.Empty(await db.Jobs.ToListAsync(Ct));
        Assert.Empty(await db.Costs.ToListAsync(Ct));
        Assert.Empty(await db.Settings.ToListAsync(Ct));
    }

    [Fact]
    public void Model_has_no_changes_missing_from_the_migrations()
    {
        // The design-time model needs no connection, so this runs without Docker too.
        using var db = new KennyDbDesignTimeFactory().CreateDbContext([]);

        Assert.False(db.Database.HasPendingModelChanges(), "Add a migration: dotnet ef migrations add <Name> --project src/Kenny.Core --startup-project src/Kenny.Core --output-dir Data/Migrations");
    }

    [Fact]
    public async Task Deleted_job_link_migration_preserves_existing_jobs_and_settings()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var db = database.CreateDbContext();
        var id = JobFolders.NewId();
        db.Jobs.Add(new Job { Id = id, User = "tester", Scanner = "Fake", Preset = "page-by-page", Created = Noon, Updated = Noon });
        db.Settings.Add(new SettingRow { Key = "general", Json = """{"dailyLimitUsd":2}""", ChangedBy = "tester", Changed = Noon });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261229112611_AddDocumentChunks", Ct);

        await migrator.MigrateAsync(cancellationToken: Ct);

        var job = await db.Jobs.SingleAsync(j => j.Id == id, Ct);
        Assert.False(job.HasDeletedDocument);
        Assert.Equal("Fake", job.Scanner);
        using var settings = System.Text.Json.JsonDocument.Parse((await db.Settings.SingleAsync(s => s.Key == "general", Ct)).Json);
        Assert.Equal(2, settings.RootElement.GetProperty("dailyLimitUsd").GetInt32());
    }

    [Fact]
    public async Task Upgrade_from_v0_10_2_preserves_synthetic_archive_data()
    {
        using var database = PostgresFixture.Instance.CreateDatabase(empty: true);
        await using var db = database.CreateDbContext();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261227173735_AddCorrespondentConsolidation", Ct);

        var accountSeed = new Account
        {
            Username = "upgrade-owner",
            NormalizedUsername = "UPGRADE-OWNER",
            DisplayName = "Upgrade Owner",
            Language = "en",
            PasswordHash = "synthetic",
            IsAdmin = true,
            SecurityStamp = "synthetic-stamp",
            Created = Noon,
            Changed = Noon,
            LastScanner = "Fake",
            LastPreset = "page-by-page",
        };
        db.Accounts.Add(accountSeed);
        await db.SaveChangesAsync(Ct);

        db.Settings.Add(new SettingRow
        {
            Key = "general",
            Json = """{"dailyLimitUsd":2,"spendingCapUsd":25}""",
            ChangedBy = "upgrade-owner",
            Changed = Noon,
        });
        var document = new Document
        {
            OwnerId = accountSeed.Id,
            Source = "synthetic",
            SourceItemId = "upgrade-fixture",
            SourcePart = 1,
            FiledAt = Noon,
            ReviewedBy = "upgrade-owner",
            ReviewedAt = Noon,
            HouseholdVisible = true,
            Title = "Upgrade title",
            Summary = "Synthetic upgrade summary",
            DocumentDate = new DateOnly(2026, 12, 20),
        };
        document.Assets.Add(new DocumentAsset
        {
            DocumentId = document.Id,
            Kind = DocumentAssetKind.Original,
            Sha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
            MediaType = "application/pdf",
        });
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO jobs (
                id, user_name, scanner, preset, source, mode, state, scanning, pages, blank_pages,
                tesseract_characters, tesseract_ms, ocr_characters, ocr_pages, ocr_ms,
                chat_prompt_tokens, chat_completion_tokens, chat_ms, cost_micro_usd,
                exact_duplicate, document_id, reviewed_by, reviewed, created, updated)
            VALUES (
                '0123456789abcdef0123456789abcdef', 'upgrade-owner', 'Fake', 'page-by-page', 'Pdf', 'PageByPage', 'Done',
                false, 2, 0, 20, 300, 40, 2, 400, 10, 8, 500, 25, false,
                {document.Id}, 'upgrade-owner', '2026-12-20 12:34:56+00',
                '2026-12-20 12:34:56+00', '2026-12-20 12:35:00+00')
            """, Ct);

        await migrator.MigrateAsync(cancellationToken: Ct);

        var account = await db.Accounts.SingleAsync(a => a.Username == "upgrade-owner", Ct);
        Assert.True(account.IsAdmin);
        Assert.Equal("Upgrade Owner", account.DisplayName);
        Assert.Equal("page-by-page", account.LastPreset);

        var migratedDocument = await db.Documents.Include(d => d.Assets).SingleAsync(d => d.Id == document.Id, Ct);
        Assert.Equal("Upgrade title", migratedDocument.Title);
        Assert.Equal("Synthetic upgrade summary", migratedDocument.Summary);
        Assert.Equal("synthetic", migratedDocument.Source);
        Assert.True(migratedDocument.HouseholdVisible);
        var asset = Assert.Single(migratedDocument.Assets);
        Assert.Equal(DocumentAssetKind.Original, asset.Kind);
        Assert.Equal("application/pdf", asset.MediaType);

        var job = await db.Jobs.SingleAsync(j => j.Id == "0123456789abcdef0123456789abcdef", Ct);
        Assert.Equal(JobState.Done, job.State);
        Assert.Equal(document.Id, job.DocumentId);
        Assert.Equal(2, job.Pages);
        Assert.False(job.HasDeletedDocument);

        using var settingDocument = System.Text.Json.JsonDocument.Parse(
            (await db.Settings.SingleAsync(s => s.Key == "general", Ct)).Json);
        Assert.Equal(25, settingDocument.RootElement.GetProperty("spendingCapUsd").GetInt32());

        await migrator.MigrateAsync("20261227173735_AddCorrespondentConsolidation", Ct);

        await using var connection = new NpgsqlConnection(database.Connection.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var countCommand = connection.CreateCommand();
        countCommand.CommandText = """
            SELECT
                (SELECT count(*) FROM accounts WHERE username = 'upgrade-owner'),
                (SELECT count(*) FROM documents WHERE source_item_id = 'upgrade-fixture'),
                (SELECT count(*) FROM document_assets),
                (SELECT count(*) FROM jobs WHERE id = '0123456789abcdef0123456789abcdef'),
                (SELECT count(*) FROM settings WHERE key = 'general')
            """;
        await using var reader = await countCommand.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal(1, reader.GetInt32(0));
        Assert.Equal(1, reader.GetInt32(1));
        Assert.Equal(1, reader.GetInt32(2));
        Assert.Equal(1, reader.GetInt32(3));
        Assert.Equal(1, reader.GetInt32(4));

        await migrator.MigrateAsync(cancellationToken: Ct);
        Assert.Equal(1, await db.Accounts.CountAsync(a => a.Username == "upgrade-owner", Ct));
        Assert.Equal(1, await db.Documents.CountAsync(d => d.SourceItemId == "upgrade-fixture", Ct));
    }

    [Fact]
    public async Task Times_round_trip_in_utc()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using (var db = database.CreateDbContext())
        {
            db.Jobs.Add(new Job { Id = "0123456789abcdef0123456789abcdef", User = "tester", Scanner = "Fake", Preset = "page-by-page", Created = Noon, Updated = Noon, Reviewed = Noon });
            db.Costs.Add(new Cost { JobId = "0123456789abcdef0123456789abcdef", Kind = CostKind.Ocr, Time = Noon, Units = 1, MicroUsd = 4000 });
            db.Settings.Add(new SettingRow { Key = "general", Json = "{}", ChangedBy = "tester", Changed = Noon });
            await db.SaveChangesAsync(Ct);
        }

        await using var reread = database.CreateDbContext();
        var job = await reread.Jobs.SingleAsync(Ct);
        var cost = await reread.Costs.SingleAsync(Ct);
        var setting = await reread.Settings.SingleAsync(Ct);
        Assert.All([job.Created, job.Updated, job.Reviewed ?? default, cost.Time, setting.Changed], time =>
        {
            Assert.Equal(Noon, time);
            Assert.Equal(TimeSpan.Zero, time.Offset);
        });
    }

    [Fact]
    public async Task Concurrent_changes_to_one_job_are_not_lost()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var store = new JobStore(database, new JobEvents(), TimeProvider.System);
        var job = await store.AddAsync(new Job { Id = JobFolders.NewId(), User = "tester", Scanner = "Fake", Preset = "page-by-page", Created = DateTimeOffset.UtcNow, Updated = DateTimeOffset.UtcNow }, Ct);

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => store.UpdateAsync(job.Id, j => j.Pages++, Ct), Ct)));

        Assert.Equal(20, (await store.GetAsync(job.Id, Ct))?.Pages);
    }

    [Fact]
    public async Task Kenny_does_not_start_with_incomplete_database_settings()
    {
        var connection = new DatabaseConnection(new DatabaseOptions { Host = "", Name = "kenny", User = "kenny", PasswordFile = "/nowhere" });

        Assert.Equal(DatabaseStartResult.InvalidSettings, await Startup(connection).RunAsync(Ct));
    }

    [Fact]
    public async Task Kenny_does_not_start_without_the_password_file()
    {
        using var folder = new TempFolder();
        var connection = new DatabaseConnection(new DatabaseOptions { Host = "localhost", PasswordFile = Path.Combine(folder.Path, "missing") });

        Assert.Equal(DatabaseStartResult.NoPassword, await Startup(connection).RunAsync(Ct));
    }

    [Fact]
    public async Task Kenny_does_not_start_when_the_database_does_not_answer()
    {
        // A host starting with / is a Unix socket folder for Npgsql: nothing listens there, and no network is touched.
        using var folder = new TempFolder();
        var password = Path.Combine(folder.Path, "postgres_password");
        await File.WriteAllTextAsync(password, "synthetic", Ct);
        var connection = new DatabaseConnection(new DatabaseOptions { Host = Path.Combine(folder.Path, "no-socket"), PasswordFile = password });

        Assert.Equal(DatabaseStartResult.Unreachable, await Startup(connection).RunAsync(Ct));
    }

    [Fact]
    public async Task Kenny_does_not_start_when_the_database_refuses_the_password()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        using var folder = new TempFolder();
        var wrong = Path.Combine(folder.Path, "postgres_password");
        await File.WriteAllTextAsync(wrong, "not-the-password", Ct);
        var options = database.Options;
        var connection = new DatabaseConnection(new DatabaseOptions { Host = options.Host, Port = options.Port, Name = options.Name, User = options.User, PasswordFile = wrong });

        Assert.Equal(DatabaseStartResult.Refused, await Startup(connection).RunAsync(Ct));
    }

    [Fact]
    public async Task With_migrate_on_startup_off_pending_migrations_stop_the_start_until_the_command_applies_them()
    {
        using var database = PostgresFixture.Instance.CreateDatabase(empty: true);
        database.Options.MigrateOnStartup = false;
        var startup = Startup(database.Connection, database);
        using var output = new StringWriter();
        var command = new DatabaseCommand(startup, database.Connection, output);

        Assert.Equal(DatabaseStartResult.MigrationsPending, await startup.RunAsync(Ct));
        Assert.Equal(1, await command.RunAsync(["status"], Ct));
        Assert.Empty((await startup.ReadSchemaAsync(Ct)).Applied);

        Assert.Equal(0, await command.RunAsync(["migrate"], Ct));

        Assert.Equal(DatabaseStartResult.Ready, await startup.RunAsync(Ct));
        Assert.Equal(0, await command.RunAsync(["status"], Ct));
        Assert.Contains("The database is up to date.", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_command_rebuilds_the_search_data_and_reports_counts_only()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var db = database.CreateDbContext();
        db.Add(new Kenny.Core.Documents.Correspondent { Name = "Geheimer Absender" });
        await db.SaveChangesAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("TRUNCATE search_words", Ct);
        using var output = new StringWriter();

        Assert.Equal(0, await new DatabaseCommand(Startup(database.Connection, database), database.Connection, output).RunAsync(["rebuild-search"], Ct));

        Assert.Equal(2, await db.Set<Kenny.Core.Documents.SearchWord>().CountAsync(Ct));
        Assert.StartsWith("Rebuilt the search data of 0 documents (2 words) in ", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_database_newer_than_kenny_is_refused_unless_kenny_migrates_on_startup()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using (var db = database.CreateDbContext())
        {
            var history = db.GetService<IHistoryRepository>();
            await db.Database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow("99990101000000_FromTheFuture", "10.0.0")), Ct);
        }
        var startup = Startup(database.Connection, database);
        using var output = new StringWriter();

        Assert.Equal(DatabaseStartResult.Ready, await startup.RunAsync(Ct));
        database.Options.MigrateOnStartup = false;
        Assert.Equal(DatabaseStartResult.SchemaNewer, await startup.RunAsync(Ct));
        Assert.Equal(1, await new DatabaseCommand(startup, database.Connection, output).RunAsync(["migrate"], Ct));
        Assert.Contains("SchemaNewer", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Readiness_is_unhealthy_when_the_database_does_not_answer()
    {
        using var folder = new TempFolder();
        var password = Path.Combine(folder.Path, "postgres_password");
        await File.WriteAllTextAsync(password, "synthetic", Ct);
        var check = new DatabaseHealthCheck(new DatabaseConnection(new DatabaseOptions { Host = Path.Combine(folder.Path, "no-socket"), PasswordFile = password }));

        var result = await check.CheckHealthAsync(new HealthCheckContext(), Ct);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
    }

    [Fact]
    public void Nas_template_runs_the_same_postgresql_image_as_development()
    {
        var nas = PostgresFixture.ImageIn(Path.Combine(AppContext.BaseDirectory, "deploy", "docker-compose.yml"), "pgvector/pgvector");

        Assert.Equal(PostgresFixture.Image, nas);
        Assert.Contains("@sha256:", nas, StringComparison.Ordinal);
    }

    static DatabaseStartup Startup(DatabaseConnection connection, IDbContextFactory<KennyDb>? databases = null) =>
        new(connection, databases ?? new Factory(connection), Short, TimeProvider.System, NullLogger<DatabaseStartup>.Instance);

    sealed class Factory(DatabaseConnection connection) : IDbContextFactory<KennyDb>
    {
        public KennyDb CreateDbContext()
        {
            var builder = new DbContextOptionsBuilder<KennyDb>();
            KennyDb.Configure(builder, connection.ConnectionString);
            return new KennyDb(builder.Options);
        }
    }
}
