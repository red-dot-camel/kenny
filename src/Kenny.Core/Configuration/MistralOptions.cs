namespace Kenny.Core.Configuration;

public sealed class MistralOptions
{
    public string? KeyFile { get; set; }
    public string? Url { get; set; }
    public string? Model { get; set; }
    public string? OcrModel { get; set; }
    public string? EmbeddingModel { get; set; }
    public int? EmbeddingDimensions { get; set; }
    public decimal? DailyLimitUsd { get; set; }
    public decimal? ChatInputPricePerMillionUsd { get; set; }
    public decimal? ChatOutputPricePerMillionUsd { get; set; }
    public decimal? EmbeddingPricePerMillionUsd { get; set; }
    public decimal? OcrPricePerPageUsd { get; set; }
}
