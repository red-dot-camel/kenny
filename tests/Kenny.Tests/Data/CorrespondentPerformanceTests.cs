using System.Diagnostics;
using Kenny.Core.Access;
using Kenny.Core.Documents;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Tests.Data;

public sealed class CorrespondentPerformanceTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Run", "Manual")]
    public async Task Several_thousand_correspondents_keep_resolution_and_detection_bounded()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("KENNY_CORRESPONDENT_BENCHMARK") is null,
            "Set KENNY_CORRESPONDENT_BENCHMARK=1 to run the synthetic PostgreSQL benchmark.");
        using var database = PostgresFixture.Instance.CreateDatabase();
        var admin = new Account
        {
            Username = "benchmark",
            NormalizedUsername = "BENCHMARK",
            DisplayName = "Synthetic benchmark",
            IsAdmin = true,
            SecurityStamp = "benchmark",
        };
        var correspondents = Enumerable.Range(0, 5_000).Select(index => new Correspondent
        {
            Name = $"Synthetic Correspondent {index:D4} GmbH",
            NormalizedName = CorrespondentNames.Normalize($"Synthetic Correspondent {index:D4} GmbH"),
        }).ToArray();
        await using (var db = database.CreateDbContext())
        {
            db.Add(admin);
            db.AddRange(correspondents);
            await db.SaveChangesAsync(Ct);
            for (var index = 0; index < correspondents.Length; index += 25)
                db.Add(new CorrespondentAlias
                {
                    CorrespondentId = correspondents[index].Id,
                    Name = $"Synthetic correspondence {index:D4}",
                    NormalizedName = CorrespondentNames.Normalize($"Synthetic correspondence {index:D4}"),
                    Created = DateTimeOffset.UtcNow,
                });
            for (var index = 0; index < 2_000; index++)
                db.Documents.Add(new Document
                {
                    OwnerId = admin.Id,
                    Source = "synthetic-benchmark",
                    SourceItemId = index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Title = $"Synthetic document {index}",
                    Summary = "",
                    CorrespondentId = correspondents[index].Id,
                });
            await db.SaveChangesAsync(Ct);
        }
        await using (var db = database.CreateDbContext())
        {
            await db.Database.ExecuteSqlRawAsync("ANALYZE correspondents, correspondent_aliases, documents", Ct);
        }

        var caller = new SignedInUser(
            admin.Id, admin.Username, admin.DisplayName, true, admin.SecurityStamp);
        var resolver = new CorrespondentResolutionService(database);
        var resolverTimes = new List<double>(30);
        for (var index = 0; index < 5; index++)
            await resolver.ResolveAsync("Synthetic Correspondent 4321 GmbH", Ct);
        for (var index = 0; index < 30; index++)
        {
            var started = Stopwatch.GetTimestamp();
            var result = await resolver.ResolveAsync("Synthetic Correspondent 4321 GmbH", Ct);
            resolverTimes.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            Assert.Equal(CorrespondentResolutionKind.Resolved, result.Kind);
        }
        var detectionStarted = Stopwatch.GetTimestamp();
        var suggestions = await new CorrespondentDuplicateService(database).GetAsync(caller, Ct);
        var detectionMs = Stopwatch.GetElapsedTime(detectionStarted).TotalMilliseconds;
        var listStarted = Stopwatch.GetTimestamp();
        var options = await resolver.ListAsync(caller, Ct);
        var listMs = Stopwatch.GetElapsedTime(listStarted).TotalMilliseconds;
        resolverTimes.Sort();
        var resolverMedian = resolverTimes[resolverTimes.Count / 2];
        var resolverP95 = resolverTimes[(int)Math.Ceiling(resolverTimes.Count * 0.95) - 1];

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"5,000 correspondents, 200 aliases, 2,000 documents; exact resolution median={resolverMedian:F2} ms, " +
            $"p95={resolverP95:F2} ms; duplicate analysis={detectionMs:F2} ms ({suggestions.Count} bounded pairs); " +
            $"visible correspondent options={listMs:F2} ms ({options.Count} rows).");
        Assert.Equal(2_000, options.Count);
        Assert.InRange(resolverP95, 0, 1_000);
        Assert.InRange(detectionMs, 0, 10_000);
        Assert.InRange(listMs, 0, 2_000);
    }
}
