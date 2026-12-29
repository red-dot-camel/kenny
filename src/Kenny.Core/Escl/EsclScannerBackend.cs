using Kenny.Core.Configuration;

namespace Kenny.Core.Escl;

public sealed class EsclScannerBackend(EsclClientFactory clients, ScanOperation operation) : IScannerBackend
{
    public ScannerBackend Kind => ScannerBackend.Escl;

    public Task<ScanOutcome> RunAsync(
        ScannerOptions scanner,
        ScanRequest request,
        string workingDirectory,
        Func<NextDocument, CancellationToken, Task> onPage,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scanner);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(onPage);
        return operation.RunAsync(clients.Create(scanner), request, onPage, cancellationToken);
    }
}
