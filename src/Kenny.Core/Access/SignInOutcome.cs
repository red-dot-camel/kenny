namespace Kenny.Core.Access;

/// <summary>What a sign-in attempt came to. The UI turns each into a message.</summary>
public enum SignInOutcome
{
    SignedIn,
    /// <summary>Username or password empty.</summary>
    Incomplete,
    /// <summary>Paperless refused the username and password.</summary>
    WrongCredentials,
    /// <summary>Too many failed attempts from this device or for this username; try again later.</summary>
    TooManyAttempts,
    /// <summary>The credentials are right, but the user is not in the sign-in group.</summary>
    NotInGroup,
    /// <summary>The configured sign-in group does not exist in Paperless.</summary>
    GroupMissing,
    /// <summary>kenny's own Paperless token is missing or may not read users and groups.</summary>
    ServiceNotAllowed,
    /// <summary>Paperless did not answer or answered something unexpected.</summary>
    PaperlessUnavailable,
}
