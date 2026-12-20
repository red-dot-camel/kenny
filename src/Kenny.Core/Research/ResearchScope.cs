using Kenny.Core.Documents;

namespace Kenny.Core.Research;

/// <summary>The persisted R1 filters and optional R2 selection for one research question.</summary>
public sealed record ResearchScope(
    DocumentSearchRequest Search,
    IReadOnlyList<Guid> SelectedDocumentIds)
{
    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Search);
        ArgumentNullException.ThrowIfNull(SelectedDocumentIds);
        if (SelectedDocumentIds.Count > 25 || SelectedDocumentIds.Any(id => id == Guid.Empty))
            throw new ArgumentException("The research selection must contain at most 25 document IDs.", nameof(SelectedDocumentIds));
        if ((Search.Text?.Length ?? 0) > 256 || Search.Offset != 0 || Search.Limit != 25
            || Search.FromDate > Search.ThroughDate || !Enum.IsDefined(Search.Sort))
            throw new ArgumentException("Invalid research scope.", nameof(Search));
    }
}
