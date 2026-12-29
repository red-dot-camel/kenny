using Kenny.Core.Configuration;
using Kenny.Core.Ocr;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Escl;

public sealed partial class SaneScannerBackend(
    ExternalTool tools,
    IOptionsMonitor<KennyOptions> options,
    ILogger<SaneScannerBackend> logger) : IScannerBackend
{
    public const string Scanimage = "scanimage";

    public ScannerBackend Kind => ScannerBackend.Sane;

    public async Task<ScanOutcome> RunAsync(
        ScannerOptions scanner,
        ScanRequest request,
        string workingDirectory,
        Func<NextDocument, CancellationToken, Task> onPage,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scanner);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentNullException.ThrowIfNull(onPage);
        Directory.CreateDirectory(workingDirectory);
        var config = Path.Combine(workingDirectory, "sane.d");
        Directory.CreateDirectory(config);
        var environment = new Dictionary<string, string>
        {
            ["SANE_CONFIG_DIR"] = $"{config}{Path.PathSeparator}/etc/sane.d",
        };
        var device = await ResolveDeviceAsync(scanner, config, environment, workingDirectory, cancellationToken).ConfigureAwait(false);
        if (device is null)
            return new ScanOutcome(0, ScanProblem.InvalidResponse);

        var committed = 0;
        var observed = new Dictionary<string, (long Length, DateTime LastWrite)>(StringComparer.Ordinal);
        async Task WatchAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                committed += await CommitPagesAsync(workingDirectory, observed, onPage, token).ConfigureAwait(false);
                try
                {
                    await Task.Delay(100, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                }
            }
        }
        var result = await tools.RunAsync(
            options.CurrentValue.Sane.Command,
            Arguments(device, request),
            workingDirectory,
            TimeSpan.FromSeconds(options.CurrentValue.Sane.TimeoutSeconds),
            cancellationToken,
            environment,
            WatchAsync).ConfigureAwait(false);
        await Task.Delay(100, CancellationToken.None).ConfigureAwait(false);
        committed += await CommitPagesAsync(
            workingDirectory, observed, onPage, CancellationToken.None).ConfigureAwait(false);
        await Task.Delay(100, CancellationToken.None).ConfigureAwait(false);
        committed += await CommitPagesAsync(
            workingDirectory, observed, onPage, CancellationToken.None).ConfigureAwait(false);
        if (result.Succeeded || committed > 0 && result.Stderr.Contains("Out of documents", StringComparison.OrdinalIgnoreCase))
            return committed > 0
                ? new ScanOutcome(committed, null)
                : new ScanOutcome(0, request.Source == InputSource.Feeder ? ScanProblem.FeederEmpty : ScanProblem.NoPage);
        LogFailed(result.ExitCode, result.TimedOut, committed);
        return new ScanOutcome(
            committed,
            result.TimedOut ? ScanProblem.PageTimeout
                : result.Stderr.Contains("document feeder out of documents", StringComparison.OrdinalIgnoreCase) ? ScanProblem.FeederEmpty
                : result.Stderr.Contains("jam", StringComparison.OrdinalIgnoreCase) ? ScanProblem.PaperJam
                : ScanProblem.InvalidResponse);
    }

    static async Task<int> CommitPagesAsync(
        string workingDirectory,
        Dictionary<string, (long Length, DateTime LastWrite)> observed,
        Func<NextDocument, CancellationToken, Task> onPage,
        CancellationToken cancellationToken)
    {
        var committed = 0;
        foreach (var file in Directory.EnumerateFiles(workingDirectory, "page-*.png").Order(StringComparer.Ordinal))
        {
            var info = new FileInfo(file);
            var current = (info.Length, info.LastWriteTimeUtc);
            if (!observed.TryGetValue(file, out var previous) || previous != current)
            {
                observed[file] = current;
                continue;
            }
            var data = await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false);
            await onPage(
                new NextDocument(NextDocumentKind.Page, data, "image/png", 200),
                cancellationToken).ConfigureAwait(false);
            File.Delete(file);
            committed++;
        }
        return committed;
    }

    async Task<string?> ResolveDeviceAsync(
        ScannerOptions scanner,
        string config,
        IReadOnlyDictionary<string, string> environment,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(scanner.SaneDevice))
            return scanner.SaneDevice.Trim();
        var endpoint = new Uri(new Uri(scanner.Url.TrimEnd('/') + "/"), scanner.EsclRoot.TrimStart('/'));
        const string name = "kenny-scanner";
        await File.WriteAllTextAsync(
            Path.Combine(config, "airscan.conf"),
            $"[devices]{Environment.NewLine}{name} = {endpoint.AbsoluteUri.TrimEnd('/')}, escl{Environment.NewLine}",
            cancellationToken).ConfigureAwait(false);
        var result = await tools.RunAsync(
            options.CurrentValue.Sane.Command,
            ["--list-devices", "--formatted-device-list=%d%n"],
            workingDirectory,
            TimeSpan.FromSeconds(10),
            cancellationToken,
            environment).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            LogDeviceListFailed(result.ExitCode, result.TimedOut);
            return null;
        }
        return result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(line => line.EndsWith($":{name}", StringComparison.Ordinal));
    }

    public static IReadOnlyList<string> Arguments(string device, ScanRequest request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(device);
        ArgumentNullException.ThrowIfNull(request);
        var mode = request.Color switch
        {
            ColorMode.BlackAndWhite1 => "Gray",
            ColorMode.Grayscale8 => "Gray",
            _ => "Color",
        };
        var arguments = new List<string>
        {
            $"--device-name={device}",
            $"--source={(request.Source == InputSource.Platen ? "Flatbed" : request.Duplex ? "ADF Duplex" : "ADF")}",
            $"--mode={mode}",
            $"--resolution={request.Resolution}",
            "--format=png",
            "--batch=page-%03d.png",
            "--batch-start=1",
        };
        if (request.Source == InputSource.Platen)
            arguments.Add("--batch-count=1");
        return arguments;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "SANE scan failed with exit code {ExitCode}, timed out {TimedOut}, pages {Pages}")]
    partial void LogFailed(int exitCode, bool timedOut, int pages);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SANE device list failed with exit code {ExitCode}, timed out {TimedOut}")]
    partial void LogDeviceListFailed(int exitCode, bool timedOut);
}
