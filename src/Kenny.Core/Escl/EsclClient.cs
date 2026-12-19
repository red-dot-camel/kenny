namespace Kenny.Core.Escl;

/// <summary>
/// eSCL client for one scanner. The <see cref="HttpClient"/> carries the scanner's base address;
/// <paramref name="esclRoot"/> is the path of the eSCL service, normally <c>/eSCL</c>.
/// </summary>
public sealed class EsclClient(HttpClient http, string esclRoot = "/eSCL")
{
    readonly string _root = "/" + esclRoot.Trim('/');

    public async Task<ScannerCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken)
    {
        var xml = await http.GetStringAsync(new Uri(_root + "/ScannerCapabilities", UriKind.Relative), cancellationToken).ConfigureAwait(false);
        return EsclParser.ParseCapabilities(xml);
    }

    public async Task<ScannerStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        var xml = await http.GetStringAsync(new Uri(_root + "/ScannerStatus", UriKind.Relative), cancellationToken).ConfigureAwait(false);
        return EsclParser.ParseStatus(xml);
    }
}
