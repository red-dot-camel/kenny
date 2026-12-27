namespace Kenny.Core.Documents;

/// <summary>An archive correspondent shared by documents.</summary>
public sealed class Correspondent
{
    string _name = "";

    public int Id { get; init; }
    public required string Name
    {
        get => _name;
        set
        {
            _name = value;
            NormalizedName = CorrespondentNames.Normalize(value);
        }
    }
    public string NormalizedName { get; set; } = "";
    public int Revision { get; set; } = 1;
    public int? MergedIntoId { get; set; }
    public Correspondent? MergedInto { get; set; }
    public IList<CorrespondentAlias> Aliases { get; } = new List<CorrespondentAlias>();
}

/// <summary>One confirmed spelling that resolves to a correspondent identity.</summary>
public sealed class CorrespondentAlias
{
    string _name = "";

    public int Id { get; init; }
    public int CorrespondentId { get; set; }
    public required string Name
    {
        get => _name;
        set
        {
            _name = value;
            NormalizedName = CorrespondentNames.Normalize(value);
        }
    }
    public required string NormalizedName { get; set; }
    public DateTimeOffset Created { get; init; }
    public Guid? ConsolidationId { get; set; }
}
