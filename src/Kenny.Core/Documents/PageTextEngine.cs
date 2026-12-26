namespace Kenny.Core.Documents;

/// <summary>Stable keys for page-text producers. Additional producers do not require a schema change.</summary>
public static class PageTextEngine
{
    public const string Tesseract = "Tesseract";
    public const string Mistral = "Mistral";
    public const string Embedded = "Embedded";
}
