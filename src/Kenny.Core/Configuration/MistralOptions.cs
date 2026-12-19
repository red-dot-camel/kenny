namespace Kenny.Core.Configuration;

public sealed class MistralOptions
{
    /// <summary>File holding the API key; never the key itself.</summary>
    public string KeyFile { get; set; } = "/run/secrets/mistral_key";

    public string Model { get; set; } = "mistral-large-4-0";
    public string OcrModel { get; set; } = "mistral-ocr-latest";

    /// <summary>Estimated cost per day after which paid requests stop (decision 16).</summary>
    public decimal DailyLimitUsd { get; set; } = 2m;
}
