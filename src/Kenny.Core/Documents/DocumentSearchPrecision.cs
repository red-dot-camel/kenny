namespace Kenny.Core.Documents;

/// <summary>How closely the results of a text search match what was typed.</summary>
public enum DocumentSearchPrecision
{
    /// <summary>Every result contains everything that was typed.</summary>
    Direct,

    /// <summary>A few such results come first; documents with similar words follow.</summary>
    DirectThenClose,

    /// <summary>No document contains everything; these have similar words or most of the words.</summary>
    Close,
}
