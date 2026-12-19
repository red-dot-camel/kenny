using Kenny.Core.Escl;
using Kenny.Core.Paperless;
using Kenny.Tests.Escl;
using Kenny.Tests.Paperless;
using Kenny.Web.Components;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Web;

/// <summary>
/// kenny in memory with settings from the test. The environment "Testing" keeps appsettings.Development.json out.
/// With a <see cref="FakeScannerFactory"/>, eSCL requests go to the in-memory fake scanner.
/// Jobs and the database live in a temporary folder that is deleted afterwards.
/// With <paramref name="signedIn"/> every request is signed in as <see cref="TestUser"/>; without it the real cookie
/// sign-in applies, against <paramref name="paperless"/> when given.
/// </summary>
public sealed class KennyWebFactory(
    IReadOnlyDictionary<string, string?> settings,
    FakeScannerFactory? scanner = null,
    bool signedIn = true,
    FakePaperless? paperless = null) : WebApplicationFactory<App>
{
    readonly TempFolder _data = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");
        builder.UseSetting("Kenny:Jobs:Folder", Path.Combine(_data.Path, "jobs"));
        builder.UseSetting("Kenny:Jobs:Database", Path.Combine(_data.Path, "kenny.db"));
        builder.UseSetting("Kenny:SignIn:KeyFolder", Path.Combine(_data.Path, "keys"));
        builder.UseSetting("Kenny:Settings:Database", Path.Combine(_data.Path, "settings.db"));
        // kenny refuses to start without a valid context.json.
        builder.UseSetting("Kenny:Context:File", Path.Combine(AppContext.BaseDirectory, "examples", "context.example.json"));
        foreach (var (key, value) in settings)
            builder.UseSetting(key, value);

        if (signedIn)
        {
            builder.ConfigureTestServices(services => services
                .AddAuthentication(o => o.DefaultScheme = TestUser.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestUser>(TestUser.SchemeName, _ => { }));
        }

        if (paperless is not null)
        {
            var token = Path.Combine(_data.Path, "paperless_token");
            File.WriteAllText(token, FakePaperless.Token);
            builder.UseSetting("Kenny:Paperless:TokenFile", token);
            builder.ConfigureTestServices(services => services
                .AddHttpClient<PaperlessClient>()
                .ConfigurePrimaryHttpMessageHandler(() => paperless));
        }

        if (scanner is not null)
        {
            builder.ConfigureTestServices(services => services
                .AddHttpClient(EsclClientFactory.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => scanner.Server.CreateHandler()));
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync().ConfigureAwait(false);
        _data.Dispose();
    }
}
