using Kenny.Core;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Escl;
using Kenny.Core.Jobs;
using Kenny.Core.Ocr;
using Kenny.Core.Paperless;
using Kenny.Tests.Data;
using Kenny.Tests.Escl;
using Kenny.Tests.Paperless;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Kenny.Tests.Jobs;

/// <summary>
/// kenny's job services against the in-memory fake scanner, with short waits, a temporary data folder and a database of
/// its own in the test PostgreSQL (skipped without Docker).
/// </summary>
public sealed class JobHarness : IAsyncDisposable
{
    public const string ScannerName = "Fake";
    public const string PageByPage = "page-by-page";
    public const string Duplex = "duplex";

    readonly TempFolder _data = new();
    readonly TestDatabase _database;
    readonly ServiceProvider _provider;
    bool _started;

    public JobHarness(ScanTimings? timings = null, Action<KennyOptions>? configure = null, params (string Key, string Value)[] scannerSettings)
    {
        _database = PostgresFixture.Instance.CreateDatabase();
        Scanner = new FakeScannerFactory(scannerSettings.ToDictionary(s => s.Key, s => (string?)s.Value));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(timings ?? Fast);
        // Against the real Mistral (the live tests) the real timeouts apply: a chat with high reasoning takes minutes.
        var probe = new KennyOptions();
        configure?.Invoke(probe);
        var live = probe.Mistral.Url == new MistralOptions().Url;
        services.AddSingleton(live ? new MistralTimings() : new MistralTimings { RetryDelay = TimeSpan.FromMilliseconds(10), RequestTimeout = TimeSpan.FromSeconds(30), ChatRetryStep = TimeSpan.FromMilliseconds(10), ChatTimeout = TimeSpan.FromSeconds(30) });
        // Jitter of up to a second per retry would slow the tests; a fixed source that returns 0 keeps them fast and deterministic.
        services.AddSingleton<Random>(new ZeroRandom());
        // Against a real Paperless (the live tests) the real timings apply, and the fake stays out.
        var livePaperless = probe.Paperless.Url != new PaperlessOptions().Url;
        services.AddSingleton(livePaperless ? new PaperlessTimings() : new PaperlessTimings
        {
            RetryDelay = TimeSpan.FromMilliseconds(10),
            RequestTimeout = TimeSpan.FromSeconds(10),
            UploadTimeout = TimeSpan.FromSeconds(10),
            TaskPoll = TimeSpan.FromMilliseconds(10),
            TaskTimeout = TimeSpan.FromSeconds(10),
        });
        services.AddOptions<KennyOptions>().Configure(o =>
        {
            o.Scanners.Add(new ScannerOptions { Name = ScannerName, Url = "http://localhost" });
            o.Presets.Add(new PresetOptions { Id = PageByPage, Label = "Page by page", Mode = ScanMode.PageByPage });
            o.Presets.Add(new PresetOptions { Id = Duplex, Label = "Duplex", Mode = ScanMode.Duplex });
            o.Jobs.Folder = System.IO.Path.Combine(_data.Path, "jobs");
            o.Mistral.KeyFile = System.IO.Path.Combine(_data.Path, "mistral_key");
            o.Paperless.Url = "http://paperless.test/";
            o.Paperless.TokenFile = System.IO.Path.Combine(_data.Path, "paperless_token");
            configure?.Invoke(o);
        });
        File.WriteAllText(System.IO.Path.Combine(_data.Path, "mistral_key"), "test-key");
        File.WriteAllText(System.IO.Path.Combine(_data.Path, "paperless_token"), FakePaperless.Token);
        services.AddSingleton(_database.Connection);
        services.AddKennyCore();
        services.AddHttpClient(EsclClientFactory.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Scanner.Server.CreateHandler());
        if (!livePaperless)
            services.AddHttpClient<PaperlessClient>().ConfigurePrimaryHttpMessageHandler(() => Paperless);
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

    /// <summary>The Paperless kenny uploads to; empty until a test adds labels and fields.</summary>
    public FakePaperless Paperless { get; } = new();

    public ReviewDrafts Drafts => _provider.GetRequiredService<ReviewDrafts>();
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

    /// <summary>Creates the jobs folder without the start-up work, for seeding. The database is migrated already.</summary>
    public Task PrepareAsync()
    {
        Folders.EnsureRoot();
        return Task.CompletedTask;
    }

    /// <summary>This harness's database, for tests that read it directly.</summary>
    public KennyDb Database() => _database.CreateDbContext();

    /// <summary>The synthetic context of the parity tests.</summary>
    public static string ParityContext => System.IO.Path.Combine(AppContext.BaseDirectory, "Rules", "Parity", "context.json");

    public Kenny.Core.Ai.MetadataAnalyzer Analyzer => _provider.GetRequiredService<Kenny.Core.Ai.MetadataAnalyzer>();

    public Kenny.Core.Ai.Spending Spending => _provider.GetRequiredService<Kenny.Core.Ai.Spending>();
    public JobProcessor Processor => _provider.GetRequiredService<JobProcessor>();
    public Kenny.Core.Access.SignInService SignIn => _provider.GetRequiredService<Kenny.Core.Access.SignInService>();

    /// <summary>Waits until the job leaves <see cref="JobState.Processing"/> and returns it.</summary>
    public async Task<Job> WaitForProcessingAsync(string jobId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(120);
        while (DateTime.UtcNow < deadline)
        {
            var job = await Store.GetAsync(jobId, Ct);
            if (job is { State: not JobState.Processing })
                return job;
            await Task.Delay(50, Ct);
        }
        throw new TimeoutException("Processing did not end.");
    }

    /// <summary>Scans with the given preset, presses Done and waits for processing.</summary>
    public async Task<Job> ScanAndProcessAsync(string preset = PageByPage)
    {
        var id = await StartJobAsync(preset);
        await WaitForScanAsync(id);
        Assert.Equal(JobCommandResult.Accepted, await Runner.FinishScanningAsync(id, Ct));
        return await WaitForProcessingAsync(id);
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

    /// <summary>A job waiting in review with a synthetic PDF and the given draft, without scanning or processing.</summary>
    public async Task<string> SeedReviewAsync(ReviewDraft draft, string? mistralText = null, byte[]? pdf = null)
    {
        var id = JobFolders.NewId();
        Folders.Create(id);
        await Store.AddAsync(new Job { Id = id, User = "tester", Scanner = ScannerName, Preset = PageByPage, State = JobState.Review, Pages = 1, Created = DateTimeOffset.UtcNow, Updated = DateTimeOffset.UtcNow }, Ct);
        await Folders.WriteAsync(id, JobFolders.DocumentPdf, pdf ?? SyntheticPdf(id), Ct);
        if (mistralText is not null)
            await Folders.WriteTextAsync(id, JobFolders.MistralText, mistralText, Ct);
        await Drafts.SaveAsync(id, draft, Ct);
        return id;
    }

    /// <summary>Bytes that stand for a PDF; Paperless (fake) only computes their checksum.</summary>
    public static byte[] SyntheticPdf(string seed) => System.Text.Encoding.UTF8.GetBytes("%PDF-1.7 synthetic " + seed);

    /// <summary>Waits until the job leaves <see cref="JobState.Uploading"/> and <see cref="JobState.Finishing"/> and returns it.</summary>
    /// <param name="jobId">The job.</param>
    /// <param name="timeout">How long to wait; 30 s by default, enough for the fake Paperless. A real one runs its own OCR.</param>
    public async Task<Job> WaitForUploadAsync(string jobId, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        Job? job = null;
        while (DateTime.UtcNow < deadline)
        {
            job = await Store.GetAsync(jobId, Ct);
            if (job is { State: not (JobState.Uploading or JobState.Finishing) })
                return job;
            await Task.Delay(20, Ct);
        }
        throw new TimeoutException($"The upload did not end; it was at {job?.UploadStep?.ToString() ?? "no step"}.");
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
        _database.Dispose();
        await Scanner.DisposeAsync();
        Paperless.Dispose();
        _data.Dispose();
    }

    sealed class ZeroRandom : Random
    {
        public override double NextDouble() => 0;
    }
}
