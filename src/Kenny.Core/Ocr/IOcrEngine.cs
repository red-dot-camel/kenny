namespace Kenny.Core.Ocr;

/// <summary>Reads a PDF and returns text in provider page order.</summary>
public interface IOcrEngine
{
    string Key { get; }
    string Provider { get; }
    string Model { get; }
    bool IsRemote { get; }
    decimal PricePerPageUsd { get; }

    /// <summary>
    /// Reads <paramref name="pdf"/>. Engines that produce a searchable PDF write it to <paramref name="outputPdf"/>;
    /// other engines require it to be null.
    /// </summary>
    Task<OcrEngineResult> ReadAsync(string pdf, string? outputPdf, CancellationToken cancellationToken);
}
