using System.Text;
using System.Text.Json;
using Kenny.Core.Documents;
using Kenny.Core.Research;

namespace Kenny.Web.Research;

/// <summary>URL-safe research scope shared by results and Ask Kenny; no document content is encoded.</summary>
public static class ResearchScopeCodec
{
    const int MaxLength = 20_000;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Encode(ResearchScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        scope.Validate();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(scope, Json);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static ResearchScope Decode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Default();
        if (value.Length > MaxLength)
            throw new ArgumentException("The research scope URL is too long.", nameof(value));
        var padded = value.Replace('-', '+').Replace('_', '/')
            + new string('=', (4 - value.Length % 4) % 4);
        ResearchScope? scope;
        try
        {
            scope = JsonSerializer.Deserialize<ResearchScope>(Convert.FromBase64String(padded), Json);
        }
        catch (Exception e) when (e is FormatException or JsonException or ArgumentException)
        {
            throw new ArgumentException("The research scope URL is invalid.", nameof(value), e);
        }
        scope?.Validate();
        return scope ?? throw new ArgumentException("The research scope URL is invalid.", nameof(value));
    }

    public static ResearchScope Default() =>
        new(new DocumentSearchRequest { Limit = 25 }, []);

    public static string Escape(string encoded) => Uri.EscapeDataString(encoded);

    public static string Summary(ResearchScope scope)
    {
        var filters = new List<string>();
        if (!string.IsNullOrWhiteSpace(scope.Search.Text))
            filters.Add($"text {scope.Search.Text}");
        if (scope.Search.CorrespondentId is int correspondent)
            filters.Add($"correspondent {correspondent}");
        if (scope.Search.TypeId is int type)
            filters.Add($"type {type}");
        if (scope.Search.TagIds.Count > 0)
            filters.Add($"{scope.Search.TagIds.Count} tags");
        if (scope.Search.FromDate is DateOnly from)
            filters.Add($"from {from:yyyy-MM-dd}");
        if (scope.Search.ThroughDate is DateOnly through)
            filters.Add($"through {through:yyyy-MM-dd}");
        if (scope.Search.NumericRanges.Count > 0)
            filters.Add($"{scope.Search.NumericRanges.Count} numeric filters");
        return filters.Count == 0 ? "all visible archive documents" : string.Join(", ", filters);
    }
}
