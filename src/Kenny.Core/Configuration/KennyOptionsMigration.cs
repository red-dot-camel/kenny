using Microsoft.Extensions.Options;

namespace Kenny.Core.Configuration;

/// <summary>Migrates legacy Mistral and OCR keys before validation and application services consume the options.</summary>
public sealed class KennyOptionsMigration : IPostConfigureOptions<KennyOptions>
{
    public void PostConfigure(string? name, KennyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var legacy = options.Mistral;
        if (legacy.KeyFile is { } keyFile)
        {
            options.Ai.KeyFile = keyFile;
            options.Ocr.KeyFile = keyFile;
        }
        if (legacy.Url is { } url)
        {
            options.Ai.Url = url;
            options.Ocr.Url = url;
        }
        if (legacy.Model is { } model)
            options.Ai.Model = model;
        if (legacy.OcrModel is { } ocrModel)
            options.Ocr.Model = ocrModel;
        if (legacy.EmbeddingModel is { } embeddingModel)
            options.Ai.Embeddings.Model = embeddingModel;
        if (legacy.EmbeddingDimensions is { } dimensions)
            options.Ai.Embeddings.Dimensions = dimensions;
        if (legacy.DailyLimitUsd is { } dailyLimit)
            options.Ai.DailyLimitUsd = dailyLimit;
        if (legacy.ChatInputPricePerMillionUsd is { } inputPrice)
            options.Ai.ChatInputPricePerMillionUsd = inputPrice;
        if (legacy.ChatOutputPricePerMillionUsd is { } outputPrice)
            options.Ai.ChatOutputPricePerMillionUsd = outputPrice;
        if (legacy.EmbeddingPricePerMillionUsd is { } embeddingPrice)
            options.Ai.Embeddings.PricePerMillionUsd = embeddingPrice;
        if (legacy.OcrPricePerPageUsd is { } ocrPrice)
            options.Ocr.PricePerPageUsd = ocrPrice;
        if (options.Ocr.Engine is { } provider)
            options.Ocr.Provider = provider;
        if (options.Ocr.MistralRetentionConfirmed)
            options.Ocr.RetentionConfirmed = true;
    }
}
