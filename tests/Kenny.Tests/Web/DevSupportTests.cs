using System.Net;
using System.Text.Encodings.Web;
using Kenny.Core.Access;
using Kenny.Tests.Escl;
using Kenny.Web.Access;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Tests.Web;

public sealed class DevSupportTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Development_support_is_hidden_from_navigation_and_available_to_admins_only_in_development()
    {
        await using var scanner = new FakeScannerFactory(new Dictionary<string, string?>());
        var settings = new Dictionary<string, string?>
        {
            ["Kenny:Scanners:0:Name"] = "Test scanner",
            ["Kenny:Scanners:0:Url"] = "http://fake-scanner",
        };
        await using var app = new KennyWebFactory(settings, scanner, environment: "Development");
        using var client = app.CreateClient();

        var page = await client.GetStringAsync(new Uri("/dev-support", UriKind.Relative), Ct);
        var home = await client.GetStringAsync(new Uri("/", UriKind.Relative), Ct);

        Assert.Contains("Development support", page, StringComparison.Ordinal);
        Assert.Contains("Import documents", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Kenny sniffed everywhere", page, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\belse\s*\{", page);
        Assert.DoesNotContain("dev-support", home, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Development_support_requires_authentication()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>(), signedIn: false, environment: "Development");
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(new Uri("/dev-support", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/sign-in", response.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Development_support_refuses_non_admins()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>(), environment: "Development");
        await using var nonAdmin = app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddAuthentication(options => options.DefaultScheme = "NonAdmin")
                .AddScheme<AuthenticationSchemeOptions, NonAdminUser>("NonAdmin", _ => { })));
        using var client = nonAdmin.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(new Uri("/dev-support", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Development_support_is_not_available_outside_development()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>());
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(new Uri("/dev-support", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    sealed class NonAdminUser(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var principal = KennyClaims.Principal(new SignedInUser(42, "tester", "Test User", IsAdmin: false, SecurityStamp: "test"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, "NonAdmin")));
        }
    }
}
