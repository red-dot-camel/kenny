using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;

namespace Kenny.Tests.Search;

/// <summary>Files the household corpus and measures how well a search answers the labelled queries.</summary>
internal static class SearchEvaluation
{
    const int Depth = 25;

    /// <summary>Adds the corpus for one signed-in owner; hidden documents belong to another account.</summary>
    public static async Task<SignedInUser> FileAsync(KennyDb db, CancellationToken cancellationToken)
    {
        var owner = NewAccount("anna");
        var other = NewAccount("other");
        db.Accounts.AddRange(owner, other);
        await db.SaveChangesAsync(cancellationToken);
        var correspondents = new Dictionary<string, Correspondent>(StringComparer.Ordinal);
        var types = new Dictionary<string, DocumentType>(StringComparer.Ordinal);
        var tags = new Dictionary<string, DocumentTag>(StringComparer.Ordinal);
        var fields = new Dictionary<string, DocumentField>(StringComparer.Ordinal);
        static T Named<T>(Dictionary<string, T> known, string name, Func<T> create) => known.TryGetValue(name, out var found) ? found : known[name] = create();

        foreach (var item in HouseholdCorpus.Documents)
        {
            var document = new Document
            {
                // Stable IDs keep the order of equal results the same in every run.
                Id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(item.Key)).AsSpan(0, 16)),
                OwnerId = item.Hidden ? other.Id : owner.Id,
                Source = "synthetic",
                SourceItemId = item.Key,
                Title = item.Title,
                Summary = item.Summary,
                DocumentDate = item.Date,
                Correspondent = item.Correspondent is { } name ? Named(correspondents, name, () => new Correspondent { Name = name }) : null,
                Type = item.Type is { } type ? Named(types, type, () => new DocumentType { Name = type }) : null,
                TrashedAt = item.Trashed ? DateTimeOffset.UnixEpoch : null,
            };
            foreach (var tag in item.Tags)
                document.Tags.Add(Named(tags, tag, () => new DocumentTag { Name = tag }));
            foreach (var (label, value) in item.Fields ?? [])
                document.Fields.Add(new() { Field = Named(fields, label, () => new DocumentField { Name = label, Kind = DocumentFieldKind.Text }), Kind = DocumentFieldKind.Text, Text = value });
            if (item.Amount is { } amount)
                document.Fields.Add(new()
                {
                    Field = Named(fields, amount.Name, () => new DocumentField { Name = amount.Name, Kind = DocumentFieldKind.Money }),
                    Kind = DocumentFieldKind.Money,
                    Number = amount.Euro,
                    Currency = "EUR",
                });
            for (var index = 0; index < item.Pages.Length; index++)
            {
                var page = new DocumentPage { Number = index + 1, SourceNumber = index + 1 };
                page.Texts.Add(new() { Engine = PageTextEngine.Tesseract, Text = item.Pages[index] });
                document.Pages.Add(page);
            }
            db.Documents.Add(document);
        }
        await db.SaveChangesAsync(cancellationToken);
        return new(owner.Id, owner.Username, owner.DisplayName, false, owner.SecurityStamp);
    }

    /// <summary>The keys of the first results of every query, in order.</summary>
    public static async Task<IReadOnlyList<(HouseholdQuery Query, string[] Found)>> RunAsync(
        DocumentSearch search, SignedInUser caller, IReadOnlyDictionary<Guid, string> keys, CancellationToken cancellationToken,
        List<double>? times = null, IReadOnlyList<HouseholdQuery>? queries = null)
    {
        var results = new List<(HouseholdQuery, string[])>();
        foreach (var query in queries ?? HouseholdQueries.All)
        {
            var started = Stopwatch.GetTimestamp();
            var hits = await search.SearchAsync(new() { Text = query.Text, Limit = Depth }, caller, includeSemantic: false, cancellationToken);
            times?.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            results.Add((query, hits.Select(h => keys.GetValueOrDefault(h.DocumentId, "?")).ToArray()));
        }
        return results;
    }

    public static bool IsExpected(HouseholdQuery query, string key) => query.Expected.Any(expected =>
        expected.EndsWith('*') ? key.StartsWith(expected[..^1], StringComparison.Ordinal) : key == expected);

    /// <summary>1 when an expected document is among the first <paramref name="depth"/> results, otherwise 0.</summary>
    public static double Hit((HouseholdQuery Query, string[] Found) result, int depth) =>
        result.Found.Take(depth).Any(key => IsExpected(result.Query, key)) ? 1 : 0;

    /// <summary>All documents that carry the number and nothing else, up to the first page of results.</summary>
    public static bool IsExact((HouseholdQuery Query, string[] Found) result) =>
        result.Found.Length > 0 && result.Found.All(key => IsExpected(result.Query, key))
        && result.Found.Length == Math.Min(Depth, Relevant(result.Query));

    public static string Report(IReadOnlyList<(HouseholdQuery Query, string[] Found)> results)
    {
        var text = new StringBuilder();
        void Line(string name, IEnumerable<double> values)
        {
            if (values.Any())
                text.AppendLine(CultureInfo.InvariantCulture, $"{name,-48} {values.Average(),7:P1}");
        }
        foreach (var (label, part) in new[] { ("all", results), ("held out", results.Where(r => !r.Query.Tuning).ToArray()) })
        {
            var known = part.Where(r => r.Query.Kind == HouseholdQueryKind.Known).ToArray();
            var explore = part.Where(r => r.Query.Kind == HouseholdQueryKind.Explore).ToArray();
            var identifiers = part.Where(r => r.Query.Kind == HouseholdQueryKind.Identifier).ToArray();
            var nothing = part.Where(r => r.Query.Kind == HouseholdQueryKind.Nothing).ToArray();
            text.AppendLine(CultureInfo.InvariantCulture, $"== {label}: {part.Count} queries ({known.Length} known, {explore.Length} explore, {identifiers.Length} identifier, {nothing.Length} nothing)");
            Line("Known document at position 1", known.Select(r => Hit(r, 1)));
            Line("Known document in the first 3", known.Select(r => Hit(r, 3)));
            Line("Known document in the first 5", known.Select(r => Hit(r, 5)));
            Line("Known document, mean reciprocal rank", known.Select(ReciprocalRank));
            Line("Explore, precision at 5", explore.Select(r => r.Found.Take(5).Count(k => IsExpected(r.Query, k)) / (double)Math.Min(5, Relevant(r.Query))));
            Line("Explore, recall at 10", explore.Select(r => r.Found.Take(10).Count(k => IsExpected(r.Query, k)) / (double)Math.Min(10, Relevant(r.Query))));
            Line("Identifier, first result carries it", identifiers.Select(r => Hit(r, 1)));
            Line("Identifier, exactly the documents that carry it", identifiers.Select(r => IsExact(r) ? 1.0 : 0));
            Line("Answerable queries without any result", part.Where(r => r.Query.Kind != HouseholdQueryKind.Nothing).Select(r => r.Found.Length == 0 ? 1.0 : 0));
            Line("Unanswerable queries with results", nothing.Select(r => r.Found.Length > 0 ? 1.0 : 0));
        }
        text.AppendLine("== not answered in the first 3, or wrong");
        foreach (var result in results.Where(r => r.Query.Kind switch
        {
            HouseholdQueryKind.Nothing => r.Found.Length > 0,
            HouseholdQueryKind.Identifier => !IsExact(r),
            HouseholdQueryKind.Explore => r.Found.Take(5).Count(k => IsExpected(r.Query, k)) < Math.Min(5, Relevant(r.Query)),
            _ => !r.Found.Take(3).Any(k => IsExpected(r.Query, k)),
        }))
            text.AppendLine(CultureInfo.InvariantCulture, $"{result.Query.Kind} [{result.Query.Text}] -> {string.Join(", ", result.Found.Take(6))}{(result.Found.Length > 6 ? $" … {result.Found.Length}" : "")}");
        return text.ToString();
    }

    static int Relevant(HouseholdQuery query) =>
        HouseholdCorpus.Documents.Count(d => !d.Hidden && !d.Trashed && IsExpected(query, d.Key));

    static double ReciprocalRank((HouseholdQuery Query, string[] Found) result)
    {
        var index = Array.FindIndex(result.Found, key => IsExpected(result.Query, key));
        return index < 0 ? 0 : 1.0 / (index + 1);
    }

    static Account NewAccount(string name) => new()
    {
        Username = name,
        NormalizedUsername = name.ToUpperInvariant(),
        DisplayName = name,
        SecurityStamp = Guid.NewGuid().ToString("N"),
    };
}
