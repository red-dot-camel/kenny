namespace Kenny.Core.Documents;

/// <summary>
/// One index lookup for a group of the query. A hit scores <paramref name="Fixed"/> plus the weight of the field times
/// <paramref name="Factor"/>.
/// </summary>
internal sealed record SearchProbe(int Group, double Factor, double Fixed, string Query);
