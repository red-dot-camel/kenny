using Kenny.Core.Escl;
using Kenny.Tests.Escl;
using Kenny.Web.Components;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Web;

/// <summary>
/// kenny in memory with settings from the test. The environment "Testing" keeps appsettings.Development.json out.
/// With a <see cref="FakeScannerFactory"/>, eSCL requests go to the in-memory fake scanner.
/// Jobs and the database live in a temporary folder that is deleted afterwards.
/// </summary>
public sealed class KennyWebFactory(IReadOnlyDictionary<string, string?> settings, FakeScannerFactory? scanner = null) : WebApplicationFactory<App>
{
    readonly TempFolder _data = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");
        builder.UseSetting("Kenny:Jobs:Folder", Path.Combine(_data.Path, "jobs"));
        builder.UseSetting("Kenny:Jobs:Database", Path.Combine(_data.Path, "kenny.db"));
        // kenny refuses to start without a valid context.json.
        builder.UseSetting("Kenny:Context:File", Path.Combine(AppContext.BaseDirectory, "examples", "context.example.json"));
        foreach (var (key, value) in settings)
            builder.UseSetting(key, value);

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
