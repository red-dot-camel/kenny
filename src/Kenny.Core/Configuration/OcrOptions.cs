namespace Kenny.Core.Configuration;

public sealed class OcrOptions
{
    public string Provider { get; set; } = OcrEngine.Tesseract;

    /// <summary>Legacy alias for <see cref="Provider"/>.</summary>
    public string? Engine { get; set; }

    public string KeyFile { get; set; } = "/run/secrets/mistral_key";
    public string Url { get; set; } = "https://api.mistral.ai/";
    public string Model { get; set; } = "mistral-ocr-latest";
    public decimal PricePerPageUsd { get; set; } = 0.004m;

    /// <summary>Prototype mode: the owner declares that only test documents are scanned (decision 18).</summary>
    public bool TestDocumentsOnly { get; set; }

    /// <summary>Set only once the remote OCR provider has confirmed the required retention policy.</summary>
    public bool RetentionConfirmed { get; set; }

    /// <summary>Legacy alias for <see cref="RetentionConfirmed"/>.</summary>
    public bool MistralRetentionConfirmed { get; set; }
}
