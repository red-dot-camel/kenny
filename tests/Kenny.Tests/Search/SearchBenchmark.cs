using System.Diagnostics;
using System.Globalization;
using System.Text;
using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Kenny.Tests.Search;

/// <summary>
/// Measures search on a large synthetic archive in a PostgreSQL that is started for it, never in a normal test run
/// (docs/testing/verification.md, "Search benchmark"). An existing database is migrated and measured as it is.
/// </summary>
public sealed class SearchBenchmark : IDbContextFactory<KennyDb>
{
    const int Seed = 20261227;
    const int Rounds = 5;

    static readonly string[] s_misspelled =
        ["Rechnug", "Versichrung", "Waschmachine Bosch", "Kopfhörrer Sony", "Photovoltaikanlge", "Grundsteurbescheid 2024", "Ferienwohung Ostsee", "Schornsteinfger 2024"];

    static readonly string[] s_common = ["Rechnung", "Versicherung", "Rechnung Versicherung Vertrag 2024", "Rechnungen Betrag"];

    static readonly string? s_server = Environment.GetEnvironmentVariable("KENNY_BENCH_SERVER");
    static readonly string s_database = Environment.GetEnvironmentVariable("KENNY_BENCH_DATABASE") ?? "kenny_bench";

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    readonly StringBuilder _report = new();

    static string ConnectionString(string database) => new NpgsqlConnectionStringBuilder(s_server) { Database = database, CommandTimeout = 3600 }.ConnectionString;

    public KennyDb CreateDbContext()
    {
        var builder = new DbContextOptionsBuilder<KennyDb>();
        KennyDb.Configure(builder, ConnectionString(s_database));
        return new KennyDb(builder.Options);
    }

    [Fact(Explicit = true)]
    public async Task Measure()
    {
        Assert.SkipWhen(string.IsNullOrEmpty(s_server), "KENNY_BENCH_SERVER is not set.");
        var documents = int.Parse(Environment.GetEnvironmentVariable("KENNY_BENCH_DOCUMENTS") ?? "2000", CultureInfo.InvariantCulture);
        await using var db = CreateDbContext();
        var isNew = !await db.Database.CanConnectAsync(Ct);
        var started = Stopwatch.GetTimestamp();
        await db.Database.MigrateAsync(Ct);
        Report($"Migration of {(isNew ? "an empty" : "the existing")} database: {Stopwatch.GetElapsedTime(started).TotalSeconds:F1} s");
        if (isNew)
        {
            await SearchEvaluation.FileAsync(db, Ct);
            await SeedAsync(documents);
        }
        await db.Database.ExecuteSqlRawAsync("VACUUM ANALYZE", Ct);
        var owner = await db.Accounts.SingleAsync(a => a.Username == "anna", Ct);
        var caller = new SignedInUser(owner.Id, owner.Username, owner.DisplayName, false, owner.SecurityStamp);
        await ReportSizesAsync();

        var search = new DocumentSearch(this);
        Report(Line("filing one document, idle", await FileOneByOneAsync(owner.Id, 100, Ct)));
        var keys = await db.Documents.Where(d => d.Source == "synthetic").ToDictionaryAsync(d => d.Id, d => d.SourceItemId, Ct);
        if (Environment.GetEnvironmentVariable("KENNY_BENCH_QUICK") == "1")
        {
            // Each query once, for a search that needs seconds.
            var times = new List<double>();
            var answers = await SearchEvaluation.RunAsync(search, caller, keys, Ct, times);
            Report(Line("all queries, once", times));
            await MeasureAsync("misspelled", search, caller, s_misspelled.Select(q => new DocumentSearchRequest { Text = q }), 1);
            await MeasureAsync("common words", search, caller, s_common.Select(q => new DocumentSearchRequest { Text = q }), 1);
            Report(SearchEvaluation.Report(answers));
            await SaveAsync();
            return;
        }

        await MeasureAsync("first pass", search, caller, HouseholdQueries.All.Select(q => new DocumentSearchRequest { Text = q.Text }), 1);
        await MeasureAsync("all queries", search, caller, HouseholdQueries.All.Select(q => new DocumentSearchRequest { Text = q.Text }), Rounds);
        await MeasureAsync("misspelled", search, caller, s_misspelled.Select(q => new DocumentSearchRequest { Text = q }), 10);
        await MeasureAsync("phrases", search, caller, HouseholdQueries.All.Where(q => q.Text.Contains('"', StringComparison.Ordinal))
            .Select(q => new DocumentSearchRequest { Text = q.Text }), 10);
        await MeasureAsync("common words", search, caller, s_common.Select(q => new DocumentSearchRequest { Text = q }), 10);
        var tag = await db.Set<DocumentTag>().Where(t => t.Name == "Haus").Select(t => t.Id).SingleAsync(Ct);
        await MeasureAsync("filtered", search, caller, HouseholdQueries.All.Take(60).Select(q => new DocumentSearchRequest
        {
            Text = q.Text,
            TagIds = [tag],
            FromDate = new DateOnly(2020, 1, 1),
            ThroughDate = new DateOnly(2025, 12, 31),
            Sort = DocumentSearchSort.Newest,
        }), 2);
        foreach (var people in new[] { 2, 4 })
            await MeasureAsync($"{people} people at once", search, caller, HouseholdQueries.All.Select(q => new DocumentSearchRequest { Text = q.Text }), 2, people);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var filing = FileOneByOneAsync(owner.Id, int.MaxValue, stop.Token);
        await MeasureAsync("while documents are filed", search, caller, HouseholdQueries.All.Select(q => new DocumentSearchRequest { Text = q.Text }), 2);
        await stop.CancelAsync();
        Report(Line("filing one document, busy", await filing));
        Report(SearchEvaluation.Report(await SearchEvaluation.RunAsync(search, caller, keys, Ct)));
        await SaveAsync();
    }

    async Task SaveAsync()
    {
        if (Environment.GetEnvironmentVariable("KENNY_SEARCH_REPORT") is { Length: > 0 } file)
            await File.WriteAllTextAsync(file, _report.ToString(), Ct);
    }

    async Task MeasureAsync(string name, DocumentSearch search, SignedInUser caller, IEnumerable<DocumentSearchRequest> requests, int rounds, int people = 1)
    {
        var all = Enumerable.Repeat(requests.ToArray(), rounds).SelectMany(r => r).ToArray();
        var times = await Task.WhenAll(Enumerable.Range(0, people).Select(async person =>
        {
            var own = new List<double>();
            for (var index = 0; index < all.Length; index++)
            {
                var started = Stopwatch.GetTimestamp();
                await search.SearchAsync(all[(index + (person * 37)) % all.Length], caller, includeSemantic: false, Ct);
                own.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
            return own;
        }));
        Report(Line(name, [.. times.SelectMany(t => t)]));
    }

    static string Line(string name, List<double> times)
    {
        times.Sort();
        double At(double share) => times.Count == 0 ? double.NaN : times[Math.Min(times.Count - 1, (int)(times.Count * share))];
        return string.Create(CultureInfo.InvariantCulture, $"{name,-28} n={times.Count,5}  p50 {At(0.5),8:F1} ms  p95 {At(0.95),8:F1} ms  max {At(1),8:F1} ms");
    }

    async Task<List<double>> FileOneByOneAsync(int owner, int count, CancellationToken cancellationToken)
    {
        var random = new Random(Seed + 1);
        var times = new List<double>();
        while (times.Count < count && !cancellationToken.IsCancellationRequested)
        {
            await using var db = CreateDbContext();
            db.Documents.Add(SyntheticDocuments.Create(random, owner, "bench-later-" + Guid.NewGuid().ToString("N")));
            var started = Stopwatch.GetTimestamp();
            await db.SaveChangesAsync(Ct);
            times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            await Task.Delay(count == int.MaxValue ? 50 : 0, Ct);
        }
        return times;
    }

    async Task SeedAsync(int count)
    {
        var random = new Random(Seed);
        var started = Stopwatch.GetTimestamp();
        int owner;
        await using (var db = CreateDbContext())
            owner = await db.Accounts.Where(a => a.Username == "anna").Select(a => a.Id).SingleAsync(Ct);
        var names = Enumerable.Range(0, 300).Select(_ => new Correspondent { Name = SyntheticDocuments.Company(random) }).DistinctBy(c => c.Name).ToArray();
        await using (var db = CreateDbContext())
        {
            db.AddRange(names);
            await db.SaveChangesAsync(Ct);
        }
        for (var done = 0; done < count;)
        {
            await using var db = CreateDbContext();
            for (var batch = 0; batch < 100 && done < count; batch++, done++)
            {
                var document = SyntheticDocuments.Create(random, owner, $"bench-{done}");
                document.CorrespondentId = names[random.Next(names.Length)].Id;
                db.Documents.Add(document);
            }
            await db.SaveChangesAsync(Ct);
        }
        Report($"Filed {count} documents in {Stopwatch.GetElapsedTime(started).TotalSeconds:F0} s");
    }

    async Task ReportSizesAsync()
    {
        await using var connection = new NpgsqlConnection(ConnectionString(s_database));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            SELECT 'documents ' || (SELECT count(*) FROM documents) || ', pages ' || (SELECT count(*) FROM document_pages)
                || ', text ' || (SELECT pg_size_pretty(sum(octet_length(text))) FROM document_page_texts)
            UNION ALL SELECT 'database ' || pg_size_pretty(pg_database_size(current_database()))
            UNION ALL (SELECT relname || ' ' || pg_size_pretty(pg_total_relation_size(oid)) || ', indexes ' || pg_size_pretty(pg_indexes_size(oid))
                FROM pg_class WHERE relkind = 'r' AND relname IN ('documents', 'document_page_texts', 'search_words') ORDER BY relname)
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
            Report(reader.GetString(0));
    }

    void Report(string line)
    {
        _report.AppendLine(line);
        TestContext.Current.TestOutputHelper?.WriteLine(line);
    }
}
