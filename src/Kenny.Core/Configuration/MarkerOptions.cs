namespace Kenny.Core.Configuration;

/// <summary>Custom field that marks a document as uploaded by kenny, so OmNom does not analyse it again.</summary>
public sealed class MarkerOptions
{
    public string Field { get; set; } = "Quelle";
    public string Value { get; set; } = "Scan-App";
}
