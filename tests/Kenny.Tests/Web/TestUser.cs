using System.Text.Encodings.Web;
using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Web.Access;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Tests.Web;

/// <summary>Signs every request in as a synthetic admin, for tests of pages behind the sign-in.</summary>
public sealed class TestUser(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string Username = "tester";

    public static async Task EnsureAccountAsync(KennyWebFactory app, CancellationToken cancellationToken)
    {
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<KennyDb>>()
            .CreateDbContextAsync(cancellationToken);
        if (await db.Accounts.AnyAsync(a => a.Id == 42, cancellationToken))
            return;
        db.Accounts.Add(new Account
        {
            Id = 42,
            Username = Username,
            NormalizedUsername = "TESTER",
            DisplayName = "Test User",
            SecurityStamp = "test",
            IsAdmin = true,
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var principal = KennyClaims.Principal(new SignedInUser(42, Username, "Test User", IsAdmin: true, SecurityStamp: "test"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
