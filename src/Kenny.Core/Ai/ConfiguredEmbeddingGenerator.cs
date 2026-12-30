using Microsoft.Extensions.AI;

namespace Kenny.Core.Ai;

/// <summary>Routes embedding requests using the current AI mode and embedding provider.</summary>
internal sealed class ConfiguredEmbeddingGenerator(Func<IEmbeddingGenerator<string, Embedding<float>>> select)
    : IEmbeddingGenerator<string, Embedding<float>>
{
    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values, EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default) =>
        select().GenerateAsync(values, options, cancellationToken);

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        select().GetService(serviceType, serviceKey);

    public void Dispose()
    {
        // The container owns the provider clients.
    }
}
