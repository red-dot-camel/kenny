using Kenny.Core.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Ai;

/// <summary>Runs provider-neutral embedding requests through the shared daily spending budget.</summary>
public sealed class AiTaskEmbeddings(
    IEmbeddingGenerator<string, Embedding<float>> generator,
    Spending spending,
    IOptionsMonitor<KennyOptions> options)
{
    static readonly EmbeddingGeneratorMetadata Unnamed = new("local", null, "none", null);
    const string Mistral = "Mistral";

    /// <summary>The active generator's default model, used to keep stored and query embeddings compatible.</summary>
    public string Model =>
        generator.GetService<EmbeddingGeneratorMetadata>()?.DefaultModelId
        ?? options.CurrentValue.Mistral.EmbeddingModel;

    /// <summary>Returns vectors in input order, or no vectors when the provider or budget is unavailable.</summary>
    public async Task<IReadOnlyList<ReadOnlyMemory<float>>> GenerateAsync(
        IReadOnlyList<string> values,
        AiTaskSource source,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(source);
        if (values.Count == 0)
            return [];

        var metadata = generator.GetService<EmbeddingGeneratorMetadata>() ?? Unnamed;
        var mistral = options.CurrentValue.Mistral;
        var model = Model;
        var dimensions = metadata.DefaultModelDimensions ?? mistral.EmbeddingDimensions;
        var provider = metadata.ProviderName ?? Unnamed.ProviderName!;
        var units = Math.Max(1, values.Sum(value => value.Length) / 3);
        var estimated = provider == Mistral
            ? units * mistral.EmbeddingPricePerMillionUsd / 1_000_000m
            : 0;
        SpendingReservation? reservation = null;
        if (estimated > 0)
        {
            reservation = await spending.ReserveAsync(
                source, null, provider, model, CostKind.Embedding, units, estimated, cancellationToken).ConfigureAwait(false);
            if (reservation is null)
                return [];
        }

        try
        {
            var generated = await generator.GenerateAsync(
                values,
                new EmbeddingGenerationOptions { ModelId = model, Dimensions = dimensions },
                cancellationToken).ConfigureAwait(false);
            var valid = generated.Count == values.Count
                && generated.All(embedding => embedding.Vector.Length == mistral.EmbeddingDimensions);
            var actualUnits = (int)(generated.Usage?.InputTokenCount ?? 0);
            var cost = provider == Mistral
                ? actualUnits * mistral.EmbeddingPricePerMillionUsd / 1_000_000m
                : 0;
            if (reservation is not null && !valid)
                await spending.SettleAsync(reservation, 0, 0, cancellationToken).ConfigureAwait(false);
            else if (reservation is not null && actualUnits > 0)
                await spending.SettleAsync(reservation, actualUnits, cost, cancellationToken).ConfigureAwait(false);
            return valid ? generated.Select(embedding => embedding.Vector).ToArray() : [];
        }
        catch
        {
            // A provider may have accepted an embedding request before an unexpected failure, so the estimate remains reserved.
            throw;
        }
    }
}
