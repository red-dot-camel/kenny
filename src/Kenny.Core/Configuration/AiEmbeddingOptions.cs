namespace Kenny.Core.Configuration;

public sealed class AiEmbeddingOptions
{
    public string Provider { get; set; } = "Mistral";
    public string Model { get; set; } = "mistral-embed";
    public int Dimensions { get; set; } = 1024;

    /// <summary>Estimated embedding price per million input tokens.</summary>
    public decimal PricePerMillionUsd { get; set; } = 0.10m;
}
