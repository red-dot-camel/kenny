namespace Kenny.Core.Documents;

/// <summary>
/// A folded word that occurs, or once occurred, somewhere in the archive, with its German and English stems. Search
/// resolves inflections, compounds and typos here. A word can be listed twice or be left over; neither changes a result.
/// </summary>
internal sealed class SearchWord
{
    public long Id { get; init; }
    public required string Word { get; init; }
    public required string German { get; init; }
    public required string English { get; init; }
}
