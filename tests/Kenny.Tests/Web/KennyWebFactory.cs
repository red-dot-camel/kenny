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
/// </summary>
public sealed class KennyWebFactory(IReadOnlyDictionary<string, string?> settings, FakeScannerFactory? scanner = null) : WebApplicationFactory<App>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");
        foreach (var (key, value) in settings)
            builder.UseSetting(key, value);

        if (scanner is not null)
        {
            builder.ConfigureTestServices(services => services
                .AddHttpClient(EsclClientFactory.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => scanner.Server.CreateHandler()));
        }
    }
}
