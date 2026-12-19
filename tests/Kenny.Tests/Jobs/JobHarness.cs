using Kenny.Core;
using Kenny.Core.Configuration;
using Kenny.Core.Escl;
using Kenny.Core.Jobs;
using Kenny.Tests.Escl;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Kenny.Tests.Jobs;

/// <summary>kenny's job services against the in-memory fake scanner, with short waits and a temporary data folder.</summary>
public sealed class JobHarness : IAsyncDisposable
{
    public const string ScannerName = "Fake";
    public const string PageByPage = "page-by-page";
    public const string Duplex = "duplex";

    readonly TempFolder _data = new();
    readonly ServiceProvider _provider;
    bool _started;

    public JobHarness(ScanTimings? timings = null, params (string Key, string Value)[] scannerSettings)
    {
        Scanner = new FakeScannerFactory(scannerSettings.ToDictionary(s => s.Key, s => (string?)s.Value));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(timings ?? Fast);
        services.AddOptions<KennyOptions>().Configure(o =>
        {
            o.Scanners.Add(new ScannerOptions { Name = ScannerName, Url = "http://localhost" });
            o.Presets.Add(new PresetOptions { Id = PageByPage, Label = "Page by page", Mode = ScanMode.PageByPage });
            o.Presets.Add(new PresetOptions { Id = Duplex, Label = "Duplex", Mode = ScanMode.Duplex });
            o.Jobs.Folder = System.IO.Path.Combine(_data.Path, "jobs");
            o.Jobs.Database = System.IO.Path.Combine(_data.Path, "kenny.db");
        });
        services.AddKennyCore();
        services.AddHttpClient(EsclClientFactory.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Scanner.Server.CreateHandler());
        _provider = services.BuildServiceProvider();
    }

    public static ScanTimings Fast { get; } = new()
    {
        BusyWait = TimeSpan.FromMilliseconds(300),
        BusyPoll = TimeSpan.FromMilliseconds(20),
        StallTimeout = TimeSpan.FromSeconds(10),
        PagePollInitial = TimeSpan.FromMilliseconds(10),
        PagePollMax = TimeSpan.FromMilliseconds(50),
    };

    public FakeScannerFactory Scanner { get; }
    public JobRunner Runner => _provider.GetRequiredService<JobRunner>();
    public JobStore Store => _provider.GetRequiredService<JobStore>();
    public JobFolders Folders => _provider.GetRequiredService<JobFolders>();
    public EsclClient Client => new(Scanner.CreateClient());

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Runs the start-up work (database, recovery, retention). Tests that seed jobs call it afterwards.</summary>
    public async Task<JobHarness> StartAsync()
    {
        await ((IHostedService)Runner).StartAsync(Ct);
        _started = true;
        return this;
    }

    /// <summary>Creates the database without the start-up work, for seeding.</summary>
    public async Task PrepareAsync()
    {
        Folders.EnsureRoot();
        await Store.EnsureCreatedAsync(Ct);
    }

    /// <summary>Waits until no scan of the job is running and returns it.</summary>
    public async Task<Job> WaitForScanAsync(string jobId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            var job = await Store.GetAsync(jobId, Ct);
            if (job is { Scanning: false })
                return job;
            await Task.Delay(20, Ct);
        }
        throw new TimeoutException("The scan did not end.");
    }

    public async Task<string> StartJobAsync(string preset = PageByPage)
    {
        var start = await Runner.StartAsync("tester", ScannerName, preset, Ct);
        Assert.Equal(JobCommandResult.Accepted, start.Result);
        return start.JobId ?? throw new InvalidOperationException("No job ID.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_started)
            await ((IHostedService)Runner).StopAsync(CancellationToken.None);
        await _provider.DisposeAsync();
        // Pooled connections would keep the database file open.
        SqliteConnection.ClearAllPools();
        await Scanner.DisposeAsync();
        _data.Dispose();
    }
}
