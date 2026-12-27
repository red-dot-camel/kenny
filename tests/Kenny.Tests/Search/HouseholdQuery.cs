namespace Kenny.Tests.Search;

/// <summary>
/// A query and the documents a person would accept, as keys with an optional trailing <c>*</c>. Labels follow from the
/// corpus alone. <paramref name="Tuning"/> queries may guide the ranking; the others only measure it.
/// </summary>
internal sealed record HouseholdQuery(HouseholdQueryKind Kind, string Text, string[] Expected, bool Tuning = false);
