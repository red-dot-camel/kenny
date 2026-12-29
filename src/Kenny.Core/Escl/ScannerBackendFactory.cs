using Kenny.Core.Configuration;

namespace Kenny.Core.Escl;

public sealed class ScannerBackendFactory(IEnumerable<IScannerBackend> backends)
{
    public IScannerBackend Create(ScannerOptions scanner)
    {
        ArgumentNullException.ThrowIfNull(scanner);
        return backends.SingleOrDefault(backend => backend.Kind == scanner.Backend)
            ?? throw new InvalidOperationException($"Scanner backend '{scanner.Backend}' is not registered.");
    }
}
