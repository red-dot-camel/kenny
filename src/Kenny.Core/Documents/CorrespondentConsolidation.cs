namespace Kenny.Core.Documents;

/// <summary>An auditable correspondent merge and the information required to undo it safely.</summary>
public sealed class CorrespondentConsolidation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required int CanonicalId { get; init; }
    public required string CanonicalNameBefore { get; init; }
    public required string CanonicalNormalizedNameBefore { get; init; }
    public required string CanonicalNameAfter { get; init; }
    public int CanonicalRevisionAfter { get; set; }
    public required int CreatedById { get; init; }
    public DateTimeOffset Created { get; init; }
    public DateTimeOffset? Undone { get; set; }
    public int? UndoneById { get; set; }
    public IList<CorrespondentConsolidationMember> Members { get; } = new List<CorrespondentConsolidationMember>();
    public IList<CorrespondentConsolidationDocument> Documents { get; } = new List<CorrespondentConsolidationDocument>();
}

/// <summary>The active state of one identity immediately before a consolidation.</summary>
public sealed class CorrespondentConsolidationMember
{
    public Guid ConsolidationId { get; init; }
    public int CorrespondentId { get; init; }
    public required string NameBefore { get; init; }
    public required string NormalizedNameBefore { get; init; }
    public int RevisionBefore { get; init; }
}

/// <summary>One document assignment changed by a consolidation.</summary>
public sealed class CorrespondentConsolidationDocument
{
    public Guid ConsolidationId { get; init; }
    public Guid DocumentId { get; init; }
    public int CorrespondentIdBefore { get; init; }
    public int RevisionAfter { get; init; }
}
