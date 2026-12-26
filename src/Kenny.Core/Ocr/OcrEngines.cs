using Kenny.Core.Configuration;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Ocr;

/// <summary>Resolves registered OCR engines from stable provider keys.</summary>
public sealed class OcrEngines(IEnumerable<IOcrEngine> engines, IOptionsMonitor<KennyOptions> options)
{
    readonly Dictionary<string, IOcrEngine> _engines = engines
        .ToDictionary(engine => engine.Key, StringComparer.OrdinalIgnoreCase);

    public IOcrEngine Get(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _engines.TryGetValue(key, out var engine)
            ? engine
            : throw new InvalidOperationException($"OCR provider '{key}' is not registered.");
    }

    public IOcrEngine Selected
    {
        get
        {
            var provider = options.CurrentValue.Ocr.Provider;
            return Get(provider == OcrEngine.Compare ? OcrEngine.Mistral : provider);
        }
    }
}
