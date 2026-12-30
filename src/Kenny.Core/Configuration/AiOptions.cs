namespace Kenny.Core.Configuration;

public sealed class AiOptions
{
    public string Provider { get; set; } = "Mistral";

    /// <summary>File holding the provider API key; never the key itself. A leading <c>~/</c> means the home folder.</summary>
    public string KeyFile { get; set; } = "/run/secrets/mistral_key";

    public string Url { get; set; } = "https://api.mistral.ai/";
    public string Model { get; set; } = "mistral-large-4-0";
    public double Temperature { get; set; }

    public bool SupportsTemperature { get; set; } = true;
    public bool SupportsJsonObject { get; set; } = true;
    public bool SupportsReasoningEffort { get; set; } = true;

    /// <summary>Estimated cost of all paid requests per local day after which they stop.</summary>
    public decimal DailyLimitUsd { get; set; } = 2m;

    /// <summary>Estimated chat prices per million tokens.</summary>
    public decimal ChatInputPricePerMillionUsd { get; set; } = 0.70m;

    public decimal ChatOutputPricePerMillionUsd { get; set; } = 2.10m;
    public AiEmbeddingOptions Embeddings { get; set; } = new();
    public LocalAiOptions Local { get; set; } = new();

    internal bool EmbeddingsEnabled =>
        Provider != AiProvider.Local && AiProvider.Enabled(Provider) && AiProvider.Enabled(Embeddings.Provider);
}
