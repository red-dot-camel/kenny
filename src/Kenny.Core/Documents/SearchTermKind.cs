namespace Kenny.Core.Documents;

/// <summary>What a typed term looks like. Only words may match inflections, compounds and typos.</summary>
internal enum SearchTermKind
{
    Word,

    /// <summary>Several words written as one, such as <c>Kfz-Versicherung</c>.</summary>
    Hyphenated,

    /// <summary>Quoted words, matched as written.</summary>
    Phrase,

    /// <summary>A number, or letters and digits together. Never matched approximately.</summary>
    Identifier,
    Amount,
    Date,
    Year,
    Month,
}
