using Kenny.Core.Configuration;
using Kenny.Core.Paperless;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Access;

/// <summary>
/// Signs a person in with their Paperless credentials (decisions 5 and 14, docs/design.md "Sign-in and access"):
/// the password is checked with Basic authentication against their own profile, then kenny's service token looks up
/// the user and the sign-in group and checks the membership. The password is never stored or logged.
/// </summary>
public sealed partial class SignInService(
    PaperlessClient paperless,
    SignInThrottle throttle,
    IOptionsMonitor<KennyOptions> options,
    ILogger<SignInService> logger)
{
    /// <param name="username">As typed; Paperless compares it case-sensitively.</param>
    /// <param name="password">Used for this one check only.</param>
    /// <param name="client">The client's address, for the rate limit.</param>
    /// <param name="cancellationToken">Stops the requests.</param>
    public async Task<SignInResult> SignInAsync(string? username, string? password, string client, CancellationToken cancellationToken)
    {
        username = username?.Trim();
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            return new SignInResult(SignInOutcome.Incomplete);
        if (throttle.IsBlocked(client, username))
        {
            LogThrottled(username);
            return new SignInResult(SignInOutcome.TooManyAttempts);
        }

        var profile = await paperless.ProfileAsync(username, password, cancellationToken).ConfigureAwait(false);
        if (profile.Problem is PaperlessProblem.Unauthorized or PaperlessProblem.Forbidden)
        {
            throttle.Failed(client, username);
            LogRefused(username, nameof(SignInOutcome.WrongCredentials));
            return new SignInResult(SignInOutcome.WrongCredentials);
        }
        if (!profile.Succeeded || profile.Value is not { } own)
            return Unavailable(username, profile.Problem);

        var user = await paperless.UserAsync(username, cancellationToken).ConfigureAwait(false);
        if (!user.Succeeded || user.Value is not { } found)
            return Unavailable(username, user.Problem);
        if (!found.IsActive)
        {
            LogRefused(username, nameof(SignInOutcome.WrongCredentials));
            return new SignInResult(SignInOutcome.WrongCredentials);
        }

        var groupName = options.CurrentValue.Paperless.SignInGroup;
        var group = await paperless.GroupIdAsync(groupName, cancellationToken).ConfigureAwait(false);
        if (!group.Succeeded)
            return Unavailable(username, group.Problem);
        if (group.Value is not { } groupId)
        {
            LogGroupMissing(groupName);
            return new SignInResult(SignInOutcome.GroupMissing);
        }
        if (!found.Groups.Contains(groupId))
        {
            LogRefused(username, nameof(SignInOutcome.NotInGroup));
            return new SignInResult(SignInOutcome.NotInGroup);
        }

        throttle.Succeeded(username);
        var name = $"{own.FirstName} {own.LastName}".Trim();
        LogSignedIn(found.Username, found.Id);
        return new SignInResult(SignInOutcome.SignedIn, new SignedInUser(found.Id, found.Username, name.Length > 0 ? name : found.Username));
    }

    SignInResult Unavailable(string username, PaperlessProblem? problem)
    {
        var outcome = problem is PaperlessProblem.NoToken or PaperlessProblem.Unauthorized or PaperlessProblem.Forbidden
            ? SignInOutcome.ServiceNotAllowed
            : SignInOutcome.PaperlessUnavailable;
        LogUnavailable(username, problem?.ToString() ?? "none", outcome.ToString());
        return new SignInResult(outcome);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "User {User} signed in (Paperless user {UserId})")]
    partial void LogSignedIn(string user, int userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in refused for {User}: {Outcome}")]
    partial void LogRefused(string user, string outcome);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in for {User} throttled after too many failed attempts")]
    partial void LogThrottled(string user);

    [LoggerMessage(Level = LogLevel.Error, Message = "Sign-in group {Group} does not exist in Paperless")]
    partial void LogGroupMissing(string group);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in for {User} not possible: Paperless problem {Problem}, shown as {Outcome}")]
    partial void LogUnavailable(string user, string problem, string outcome);
}
