namespace Kenny.Tests.Search;

internal enum HouseholdQueryKind
{
    /// <summary>A person looks for one particular document; any expected key answers the query.</summary>
    Known,

    /// <summary>A person looks through a group; every expected key is relevant.</summary>
    Explore,

    /// <summary>A number copied from a letter; only the expected documents carry it.</summary>
    Identifier,

    /// <summary>Nothing in the archive answers the query.</summary>
    Nothing,
}
