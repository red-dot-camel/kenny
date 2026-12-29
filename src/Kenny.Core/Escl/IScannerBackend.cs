using Kenny.Core.Configuration;

namespace Kenny.Core.Escl;

public interface IScannerBackend
{
    ScannerBackend Kind { get; }

    Task<ScanOutcome> RunAsync(
        ScannerOptions scanner,
        ScanRequest request,
        string workingDirectory,
        Func<NextDocument, CancellationToken, Task> onPage,
        CancellationToken cancellationToken);
}
