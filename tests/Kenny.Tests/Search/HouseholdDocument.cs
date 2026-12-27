namespace Kenny.Tests.Search;

/// <summary>One synthetic household document; <paramref name="Key"/> names it in the expected results.</summary>
internal sealed record HouseholdDocument(
    string Key,
    string Title,
    string? Correspondent,
    string? Type,
    DateOnly? Date,
    string[] Tags,
    string Summary,
    string[] Pages,
    (string Name, string Value)[]? Fields = null,
    (string Name, decimal Euro)? Amount = null,
    bool Hidden = false,
    bool Trashed = false);
