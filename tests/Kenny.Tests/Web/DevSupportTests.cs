using System.Diagnostics;
using System.Net;
using System.Text.Encodings.Web;
using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Maintenance;
using Kenny.Tests.Data;
using Kenny.Tests.Escl;
using Kenny.Web.Access;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Tests.Web;

public sealed class DevSupportTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Development_support_is_available_in_settings_to_admins_in_every_environment(string environment)
    {
        await using var scanner = new FakeScannerFactory(new Dictionary<string, string?>());
        var settings = new Dictionary<string, string?>
        {
            ["Kenny:Scanners:0:Name"] = "Test scanner",
            ["Kenny:Scanners:0:Url"] = "http://fake-scanner",
        };
        await using var app = new KennyWebFactory(settings, scanner, environment: environment);
        using var client = app.CreateClient();

        var page = await client.GetStringAsync(new Uri("/settings/dev-support", UriKind.Relative), Ct);
        var settingsPage = await client.GetStringAsync(new Uri("/settings", UriKind.Relative), Ct);
        var home = await client.GetStringAsync(new Uri("/", UriKind.Relative), Ct);

        Assert.Contains("Development support", page, StringComparison.Ordinal);
        Assert.Contains("Import documents", page, StringComparison.Ordinal);
        Assert.Contains("Delete documents and stop Kenny", page, StringComparison.Ordinal);
        Assert.Contains("Development support", settingsPage, StringComparison.Ordinal);
        Assert.DoesNotContain("Kenny sniffed everywhere", page, StringComparison.Ordinal);
        Assert.DoesNotContain("dev-support", home, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Development_support_requires_authentication()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>(), signedIn: false, environment: "Production");
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(new Uri("/settings/dev-support", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/sign-in", response.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Development_support_refuses_non_admins()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>(), environment: "Production");
        await using var nonAdmin = app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddAuthentication(options => options.DefaultScheme = "NonAdmin")
                .AddScheme<AuthenticationSchemeOptions, NonAdminUser>("NonAdmin", _ => { })));
        using var client = nonAdmin.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(new Uri("/settings/dev-support", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var settings = await client.GetAsync(new Uri("/settings", UriKind.Relative), Ct);
        var settingsPage = await settings.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("Development support", settingsPage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Requested_reset_completes_on_restart_before_the_web_server_runs()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        using var folder = new TempFolder();
        var settings = database.Settings.ToDictionary(pair => pair.Key, pair => (string?)pair.Value);
        settings["Kenny:Jobs:Folder"] = Path.Combine(folder.Path, "jobs");
        settings["Kenny:Archive:Folder"] = Path.Combine(folder.Path, "archive");
        settings["Kenny:SignIn:KeyFolder"] = Path.Combine(folder.Path, "keys");
        int adminId;
        await using (var app = new KennyWebFactory(settings, environment: "Production"))
        {
            var admin = (await app.Services.GetRequiredService<AccountService>()
                .CreateAsync("admin", null, "synthetic-password-1", true, null, Ct)).Account;
            Assert.NotNull(admin);
            adminId = admin.Id;
            var writer = app.Services.GetRequiredService<DocumentWriter>();
            using var original = new MemoryStream("synthetic original"u8.ToArray());
            await writer.FileAsync(new DocumentFiling(new("test", "1", 1), admin.Id, "Synthetic",
                [new(1, 1, [])],
                [new(DocumentAssetKind.Original, "application/pdf", original, [new(1, 1)])]), Ct);
            Assert.True(await app.Services.GetRequiredService<DevelopmentReset>().ScheduleAsync(admin, "DELETE DOCUMENTS", Ct));
        }

        // The factory can finish disposing before the host's entry point releases its database lease.
        await using (var probe = await DatabaseLease.AcquireAsync(database.Connection, Ct))
        {
            var elapsed = Stopwatch.StartNew();
            while (!await probe.TryResetLockAsync(Ct))
            {
                Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(10), "The first host did not release its database lease.");
                await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
            }
            await probe.ReleaseResetLockAsync(Ct);
        }

        await using (var restarted = new KennyWebFactory(settings, environment: "Production"))
        {
            using var client = restarted.CreateClient();
            using var response = await client.GetAsync(new Uri("/settings/dev-support", UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            await using var db = database.CreateDbContext();
            Assert.Empty(await db.Documents.ToListAsync(Ct));
            Assert.True(await db.Accounts.AnyAsync(account => account.Id == adminId, Ct));
            Assert.Empty(Directory.GetFiles(Path.Combine(folder.Path, "archive", "originals")));
        }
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
