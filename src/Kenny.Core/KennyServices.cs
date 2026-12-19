using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Escl;
using Kenny.Core.Imaging;
using Kenny.Core.Jobs;
using Kenny.Core.Ocr;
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
        services.TryAddSingleton(new MistralTimings());
        // Retry jitter only; injectable so tests are deterministic.
        services.TryAddSingleton(Random.Shared);

        // EsclClient sets a timeout per request (10 s, 90 s while a page is read); this is only a backstop.
        services.AddHttpClient(EsclClientFactory.HttpClientName, http => http.Timeout = TimeSpan.FromMinutes(3));
        services.AddSingleton<EsclClientFactory>();
        services.AddSingleton<ScannerProbe>();
        services.AddSingleton<ScanOperation>();

        services.AddSingleton<PageEnhancer>();
        services.AddSingleton<ExternalTool>();
        services.AddSingleton<OcrMyPdf>();
        services.AddSingleton<MistralKey>();
        // The request timeout is per attempt in MistralOcrClient; this is only a backstop.
        services.AddHttpClient<MistralOcrClient>((provider, http) =>
        {
            http.BaseAddress = new Uri(provider.GetRequiredService<IOptions<KennyOptions>>().Value.Mistral.Url);
            http.Timeout = TimeSpan.FromMinutes(10);
        }).UseSocketsHttpHandler(LongLived).SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        services.AddSingleton<Spending>();
        services.AddSingleton<ArchiveContextProvider>();
        services.AddHostedService<ArchiveContextCheck>();
        services.AddHttpClient<MistralChatClient>((provider, http) =>
        {
            http.BaseAddress = new Uri(provider.GetRequiredService<IOptions<KennyOptions>>().Value.Mistral.Url);
            // The timeout is per request in MistralChatClient (900 s); this is only a backstop.
            http.Timeout = TimeSpan.FromMinutes(20);
        }).UseSocketsHttpHandler(LongLived).SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        services.AddSingleton<MetadataAnalyzer>();
        services.AddSingleton<JobProcessor>();

        services.AddDbContextFactory<KennyDb>((provider, db) =>
            db.UseSqlite($"Data Source={Path.GetFullPath(provider.GetRequiredService<IOptions<KennyOptions>>().Value.Jobs.Database)}"));
        services.AddSingleton<JobEvents>();
        services.AddSingleton<JobStore>();
        services.AddSingleton<JobFolders>();
        services.AddSingleton<JobRunner>();
        services.AddHostedService(provider => provider.GetRequiredService<JobRunner>());
        return services;
    }

    // The Mistral clients live in singletons (processor, analyser), so the handler is never replaced; pooled connections
    // are renewed instead, so a changed DNS entry is picked up (the documented pattern for long-lived clients).
    static void LongLived(SocketsHttpHandler handler, IServiceProvider provider) =>
        handler.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
}
