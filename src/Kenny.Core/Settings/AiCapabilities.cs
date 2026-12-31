using Kenny.Core.Configuration;

namespace Kenny.Core.Settings;

/// <summary>Effective archive-wide AI settings, without deployment addresses or credentials.</summary>
public sealed record AiCapabilities(string Provider, string? ChatModel, bool EmbeddingsEnabled,
    string ConfiguredOcr, bool UsesRemoteOcr, bool OcrRetentionConfirmed, bool OcrTestDocumentsOnly,
    AiOperator ChatOperator, AiOperator EmbeddingOperator, AiOperator OcrOperator,
    string EmbeddingModel, int EmbeddingDimensions)
{
    /// <summary>Projects the runtime modes without calling providers or reading credentials.</summary>
    public static AiCapabilities From(KennyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var ai = options.Ai;
        var ocr = options.Ocr;
        var enabled = AiProvider.Enabled(ai.Provider);
        return new(ai.Provider, enabled ? ai.Provider == AiProvider.Local ? ai.Local.Model : ai.Model : null,
            ai.EmbeddingsEnabled, ocr.Provider, UsesRemoteRecognition(options), ocr.RetentionConfirmed, ocr.TestDocumentsOnly,
            ai.Provider == AiProvider.Local ? AiOperator.SelfHosted : Operator(ai.Url), Operator(ai.Url), Operator(ocr.Url),
            ai.Embeddings.Model, ai.Embeddings.Dimensions);
    }

    internal static bool UsesRemoteRecognition(KennyOptions options) =>
        AiProvider.Enabled(options.Ai.Provider) && options.Ocr.Provider is OcrEngine.Mistral or OcrEngine.Compare;

    static AiOperator Operator(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && AiSettings.OfficialMistralHost(uri) is not null
            ? AiOperator.Mistral : AiOperator.Unverified;
}
