using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Configuration;

/// <summary>Migrates legacy Mistral and OCR keys before validation and application services consume the options.</summary>
public sealed class KennyOptionsMigration(IConfiguration? configuration = null) : IPostConfigureOptions<KennyOptions>
{
    public void PostConfigure(string? name, KennyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var legacy = options.Mistral;
        if (legacy.KeyFile is { } keyFile)
        {
            if (LegacyWins("Mistral:KeyFile", "Ai:KeyFile"))
                options.Ai.KeyFile = keyFile;
            if (LegacyWins("Mistral:KeyFile", "Ocr:KeyFile"))
                options.Ocr.KeyFile = keyFile;
        }
        if (legacy.Url is { } url)
        {
            if (LegacyWins("Mistral:Url", "Ai:Url"))
                options.Ai.Url = url;
            if (LegacyWins("Mistral:Url", "Ocr:Url"))
                options.Ocr.Url = url;
        }
        if (legacy.Model is { } model && LegacyWins("Mistral:Model", "Ai:Model"))
            options.Ai.Model = model;
        if (legacy.OcrModel is { } ocrModel && LegacyWins("Mistral:OcrModel", "Ocr:Model"))
            options.Ocr.Model = ocrModel;
        if (legacy.EmbeddingModel is { } embeddingModel && LegacyWins("Mistral:EmbeddingModel", "Ai:Embeddings:Model"))
            options.Ai.Embeddings.Model = embeddingModel;
        if (legacy.EmbeddingDimensions is { } dimensions && LegacyWins("Mistral:EmbeddingDimensions", "Ai:Embeddings:Dimensions"))
            options.Ai.Embeddings.Dimensions = dimensions;
        if (legacy.DailyLimitUsd is { } dailyLimit && LegacyWins("Mistral:DailyLimitUsd", "Ai:DailyLimitUsd"))
            options.Ai.DailyLimitUsd = dailyLimit;
        if (legacy.ChatInputPricePerMillionUsd is { } inputPrice
            && LegacyWins("Mistral:ChatInputPricePerMillionUsd", "Ai:ChatInputPricePerMillionUsd"))
            options.Ai.ChatInputPricePerMillionUsd = inputPrice;
        if (legacy.ChatOutputPricePerMillionUsd is { } outputPrice
            && LegacyWins("Mistral:ChatOutputPricePerMillionUsd", "Ai:ChatOutputPricePerMillionUsd"))
            options.Ai.ChatOutputPricePerMillionUsd = outputPrice;
        if (legacy.EmbeddingPricePerMillionUsd is { } embeddingPrice
            && LegacyWins("Mistral:EmbeddingPricePerMillionUsd", "Ai:Embeddings:PricePerMillionUsd"))
            options.Ai.Embeddings.PricePerMillionUsd = embeddingPrice;
        if (legacy.OcrPricePerPageUsd is { } ocrPrice && LegacyWins("Mistral:OcrPricePerPageUsd", "Ocr:PricePerPageUsd"))
            options.Ocr.PricePerPageUsd = ocrPrice;
        if (options.Ocr.Engine is { } provider && LegacyWins("Ocr:Engine", "Ocr:Provider"))
            options.Ocr.Provider = provider;
        if (LegacyWins("Ocr:MistralRetentionConfirmed", "Ocr:RetentionConfirmed")
            && (configuration is IConfigurationRoot || options.Ocr.MistralRetentionConfirmed))
            options.Ocr.RetentionConfirmed = options.Ocr.MistralRetentionConfirmed;
    }

    bool LegacyWins(string legacy, params string[] replacements)
    {
        if (configuration is not IConfigurationRoot root)
            return true;
        var providers = root.Providers.ToArray();
        var legacySource = Source(providers, KennyOptions.Section + ":" + legacy);
        return legacySource >= 0 && replacements.All(replacement =>
            legacySource > Source(providers, KennyOptions.Section + ":" + replacement));
    }

    static int Source(IConfigurationProvider[] providers, string key)
    {
        for (var index = providers.Length - 1; index >= 0; index--)
            if (providers[index].TryGet(key, out _))
                return index;
        return -1;
    }
}
