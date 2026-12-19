namespace Kenny.Core.Configuration;

public sealed class OcrOptions
{
    public OcrEngine Engine { get; set; } = OcrEngine.Tesseract;

    /// <summary>Prototype mode: only test documents are scanned, a banner says so, and uploads go only to <see cref="PaperlessOptions.TestTargets"/>.</summary>
    public bool TestDocumentsOnly { get; set; }

    /// <summary>Set only once Mistral has confirmed Zero Data Retention for the OCR endpoint.</summary>
    public bool MistralRetentionConfirmed { get; set; }
}
