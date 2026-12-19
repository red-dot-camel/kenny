using System.Globalization;
using System.Security.Claims;
using Kenny.Core.Access;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Kenny.Web.Access;

/// <summary>
/// The claims in kenny's sign-in cookie: Paperless user ID, username and display name, nothing else
/// (docs/design.md, "Sign-in and access"). The cookie is encrypted with the data protection keys.
/// </summary>
public static class KennyClaims
{
    public static ClaimsPrincipal Principal(SignedInUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.GivenName, user.DisplayName),
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        return new ClaimsPrincipal(identity);
    }

    public static string DisplayName(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.FindFirstValue(ClaimTypes.GivenName) ?? user.Identity?.Name ?? "";
    }

    /// <summary>The return address after sign-in, if it stays on kenny; otherwise the home page.</summary>
    public static string LocalReturnUrl(string? url) =>
        url is ['/', ..] && !url.StartsWith("//", StringComparison.Ordinal) && !url.StartsWith("/\\", StringComparison.Ordinal)
            ? url
            : "/";
}
