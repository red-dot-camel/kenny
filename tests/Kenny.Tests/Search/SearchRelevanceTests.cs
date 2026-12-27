using Kenny.Core.Documents;
using Kenny.Tests.Data;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Tests.Search;

/// <summary>Measures the archive search with the household corpus (docs/testing/verification.md, "Search quality").</summary>
public sealed class SearchRelevanceTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Household_queries_find_the_right_documents()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var db = database.CreateDbContext();
        var caller = await SearchEvaluation.FileAsync(db, Ct);
        var keys = await db.Documents.ToDictionaryAsync(d => d.Id, d => d.SourceItemId, Ct);

        var results = await SearchEvaluation.RunAsync(new DocumentSearch(database), caller, keys, Ct);

        var later = await SearchEvaluation.RunAsync(new DocumentSearch(database), caller, keys, Ct, queries: HouseholdQueries.Later);
        var validation = await SearchEvaluation.RunAsync(new DocumentSearch(database), caller, keys, Ct, queries: HouseholdQueries.Validation);
        var report = $"#### first\n{SearchEvaluation.Report(results)}\n#### later\n{SearchEvaluation.Report(later)}\n#### validation\n{SearchEvaluation.Report(validation)}";
        TestContext.Current.TestOutputHelper?.WriteLine(report);
        if (Environment.GetEnvironmentVariable("KENNY_SEARCH_REPORT") is { Length: > 0 } file)
            await File.WriteAllTextAsync(file, report, Ct);

        // The targets of issue #250. The validation queries only measure and may miss a synonym.
        static double Share(IReadOnlyList<(HouseholdQuery Query, string[] Found)> all, HouseholdQueryKind kind, int depth) =>
            all.Where(r => r.Query.Kind == kind).Average(r => SearchEvaluation.Hit(r, depth));
        Assert.All(new[] { results, later, validation }, set => Assert.Equal(1, Share(set, HouseholdQueryKind.Identifier, 1)));
        Assert.All(new[] { results, later, validation }, set => Assert.True(Share(set, HouseholdQueryKind.Known, 3) >= 0.9));
        Assert.True(Share(results, HouseholdQueryKind.Known, 5) >= 0.95);
        Assert.DoesNotContain("privat-diagnose", results.Concat(later).Concat(validation).SelectMany(r => r.Found));
        Assert.DoesNotContain("papierkorb", results.Concat(later).Concat(validation).SelectMany(r => r.Found));
    }
}
