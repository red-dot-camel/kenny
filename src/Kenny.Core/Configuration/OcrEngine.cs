namespace Kenny.Core.Configuration;

/// <summary>Stable OCR provider and mode keys. Additional providers do not require a new schema.</summary>
public static class OcrEngine
{
    public const string Tesseract = "Tesseract";
    public const string Mistral = "Mistral";
    public const string Compare = "Compare";
}
