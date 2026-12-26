using Kenny.Core;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Jobs;
using Kenny.Core.Ocr;
using Kenny.Tests.Data;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Configuration;

public sealed class ProviderRegistrationTests
{
    [Fact]
    public void No_ai_provider_registers_disabled_adapters_without_a_key()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(database.Connection);
        services.AddOptions<KennyOptions>().Configure(options =>
        {
            options.Ai.Provider = AiProvider.None;
            options.Ai.KeyFile = "";
        });
        services.AddKennyCore();
        using var provider = services.BuildServiceProvider();

        Assert.IsType<DisabledChatClient>(provider.GetRequiredService<IChatClient>());
        Assert.IsType<DisabledEmbeddingGenerator>(
            provider.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>());
        _ = provider.GetRequiredService<JobProcessor>();
    }

    [Fact]
    public void Configured_mistral_preset_registers_chat_embeddings_and_ocr()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(database.Connection);
        services.AddOptions<KennyOptions>().Configure(options =>
        {
            options.Ocr.Provider = OcrEngine.Mistral;
            options.Ocr.TestDocumentsOnly = true;
        });
        services.AddKennyCore();
        using var provider = services.BuildServiceProvider();

        Assert.IsType<MistralChatClient>(provider.GetRequiredService<IChatClient>());
        Assert.IsType<MistralEmbeddingGenerator>(
            provider.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>());
        Assert.IsType<MistralOcrClient>(provider.GetRequiredService<OcrEngines>().Selected);
        Assert.IsType<OcrMyPdf>(provider.GetRequiredService<OcrEngines>().Get(OcrEngine.Tesseract));
    }
}
