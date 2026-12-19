using Kenny.Core.Configuration;
using Kenny.Core.Escl;
using Kenny.Core.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Kenny.Core;

/// <summary>Registers kenny's services, so the web app and the tests wire them up the same way.</summary>
public static class KennyServices
{
    public static IServiceCollection AddKennyCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(new ScanTimings());

        // EsclClient sets a timeout per request (10 s, 90 s while a page is read); this is only a backstop.
        services.AddHttpClient(EsclClientFactory.HttpClientName, http => http.Timeout = TimeSpan.FromMinutes(3));
        services.AddSingleton<EsclClientFactory>();
        services.AddSingleton<ScannerProbe>();
        services.AddSingleton<ScanOperation>();

        services.AddDbContextFactory<KennyDb>((provider, db) =>
            db.UseSqlite($"Data Source={Path.GetFullPath(provider.GetRequiredService<IOptions<KennyOptions>>().Value.Jobs.Database)}"));
        services.AddSingleton<JobEvents>();
        services.AddSingleton<JobStore>();
        services.AddSingleton<JobFolders>();
        services.AddSingleton<JobRunner>();
        services.AddHostedService(provider => provider.GetRequiredService<JobRunner>());
        return services;
    }
}
