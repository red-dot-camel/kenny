namespace Kenny.Core.Documents;

/// <summary>The archive's words that a typed word stands for, closest first.</summary>
internal sealed record SearchVariants(string Word)
{
    /// <summary>A word such as "the" or "und" that says nothing about a document.</summary>
    public bool IsFiller { get; init; }

    /// <summary>Other inflections in German or English.</summary>
    public IReadOnlyList<string> Inflections { get; init; } = [];

    /// <summary>Compounds that end with the word, and so name a kind of it: Gebäudeversicherung for Versicherung.</summary>
    public IReadOnlyList<string> Kinds { get; init; } = [];

    /// <summary>
    /// How compounds begin with the word: Versicherungsschein for Versicherung. German drops a final e: Mietvertrag for
    /// Miete. Null for a word too short to tell.
    /// </summary>
    public string? Beginning => Word.Length switch
    {
        < 3 => null,
        > 4 when Word[^1] == 'e' => Word[..^1],
        _ => Word,
    };

    /// <summary>Other words with the word somewhere inside.</summary>
    public IReadOnlyList<string> Others { get; init; } = [];

    public IEnumerable<string> Compounds => Kinds.Concat(Others);
}
