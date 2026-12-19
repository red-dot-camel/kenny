using System.Xml;
using Kenny.Core.Configuration;
using Microsoft.Extensions.Logging;

namespace Kenny.Core.Escl;

/// <summary>Reads a scanner's capabilities and status and checks the configured presets against them.</summary>
public sealed partial class ScannerProbe(EsclClientFactory clients, ILogger<ScannerProbe> logger)
{
    public async Task<ScannerProbeResult> ProbeAsync(ScannerOptions scanner, IEnumerable<PresetOptions> presets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scanner);
        ArgumentNullException.ThrowIfNull(presets);
        var client = clients.Create(scanner);
        try
        {
            var capabilities = await client.GetCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
            var status = await client.GetStatusAsync(cancellationToken).ConfigureAwait(false);
            var checks = presets.Select(p => new PresetCheck(p, PresetAvailability.Check(p, capabilities))).ToList();
            return new ScannerProbeResult(scanner, null, capabilities, status, checks);
        }
        catch (HttpRequestException ex)
        {
            LogFailure(scanner.Name, ProbeFailure.Unreachable, ex.StatusCode is { } code ? (int)code : null);
            return Failed(scanner, ProbeFailure.Unreachable);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailure(scanner.Name, ProbeFailure.Timeout, null);
            return Failed(scanner, ProbeFailure.Timeout);
        }
        catch (Exception ex) when (ex is XmlException or FormatException)
        {
            LogFailure(scanner.Name, ProbeFailure.InvalidResponse, null);
            return Failed(scanner, ProbeFailure.InvalidResponse);
        }
    }

    static ScannerProbeResult Failed(ScannerOptions scanner, ProbeFailure failure) => new(scanner, failure, null, null, []);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Scanner {Scanner} could not be checked: {Failure}, HTTP status {StatusCode}")]
    partial void LogFailure(string scanner, ProbeFailure failure, int? statusCode);
}
