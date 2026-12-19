namespace Kenny.Core.Access;

/// <summary>What kenny keeps about a signed-in person: the Paperless user ID, the exact username and a display name.</summary>
public sealed record SignedInUser(int Id, string Username, string DisplayName);
