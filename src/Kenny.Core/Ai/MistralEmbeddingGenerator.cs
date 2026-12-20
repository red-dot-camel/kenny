using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kenny.Core.Configuration;
using Kenny.Core.Ocr;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Ai;

/// <summary>Generates float embeddings through Mistral without exposing request or response text.</summary>
public sealed partial class MistralEmbeddingGenerator(
    HttpClient http,
    MistralKey key,
    IOptionsMonitor<KennyOptions> settings,
    MistralTimings timings,
    ILogger<MistralEmbeddingGenerator> logger)
    : IEmbeddingGenerator<string, Embedding<float>>
{
    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        var input = values.ToList();
        if (input.Count == 0)
            return new GeneratedEmbeddings<Embedding<float>>();
        var model = options?.ModelId ?? settings.CurrentValue.Mistral.EmbeddingModel;
        var apiKey = await key.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (apiKey is null)
            return new GeneratedEmbeddings<Embedding<float>>();

        var body = new JsonObject
        {
            ["model"] = model,
            ["input"] = JsonSerializer.SerializeToNode(input),
            ["output_dimension"] = options?.Dimensions ?? settings.CurrentValue.Mistral.EmbeddingDimensions,
        };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("v1/embeddings", UriKind.Relative))
            {
                Content = JsonContent.Create(body),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timer.CancelAfter(timings.ChatTimeout);
            using var response = await http.SendAsync(request, timer.Token).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                LogHttp(code);
                return new GeneratedEmbeddings<Embedding<float>>();
            }
            var answer = await response.Content.ReadFromJsonAsync<JsonObject>(timer.Token).ConfigureAwait(false);
            return Read(answer, input.Count, model);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogUnreachable("Timeout");
            return new GeneratedEmbeddings<Embedding<float>>();
        }
        catch (HttpRequestException ex)
        {
            LogUnreachable(ex.HttpRequestError.ToString());
            return new GeneratedEmbeddings<Embedding<float>>();
        }
        catch (JsonException)
        {
            LogInvalidResponse();
            return new GeneratedEmbeddings<Embedding<float>>();
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceType == typeof(EmbeddingGeneratorMetadata))
        {
            var mistral = settings.CurrentValue.Mistral;
            return new EmbeddingGeneratorMetadata(
                "Mistral", new Uri(mistral.Url), mistral.EmbeddingModel, mistral.EmbeddingDimensions);
        }
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() => http.Dispose();

    GeneratedEmbeddings<Embedding<float>> Read(JsonObject? answer, int expected, string model)
    {
        var data = (answer?["data"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var sorted = new Dictionary<int, float[]>();
        foreach (var row in data)
        {
            var index = row["index"]?.GetValueKind() == JsonValueKind.Number
                ? row["index"]!.GetValue<int>()
                : sorted.Count;
            if (index < 0 || index >= expected || sorted.ContainsKey(index))
            {
                LogInvalidResponse();
                return new GeneratedEmbeddings<Embedding<float>>();
            }
            sorted[index] = row["embedding"]?.Deserialize<float[]>() ?? [];
        }
        if (sorted.Count != expected || sorted.Values.Any(vector => vector.Length == 0))
        {
            LogInvalidResponse();
            return new GeneratedEmbeddings<Embedding<float>>();
        }

        var dimensions = sorted[0].Length;
        if (sorted.Values.Any(vector => vector.Length != dimensions)
            || dimensions != settings.CurrentValue.Mistral.EmbeddingDimensions)
        {
            LogInvalidResponse();
            return new GeneratedEmbeddings<Embedding<float>>();
        }
        var generated = new GeneratedEmbeddings<Embedding<float>>(Enumerable.Range(0, expected)
            .Select(index => new Embedding<float>(sorted[index]) { ModelId = model }))
        {
            Usage = new UsageDetails
            {
                InputTokenCount = (answer?["usage"] as JsonObject)?["total_tokens"]?.GetValue<int>(),
            },
        };
        return generated;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mistral embeddings: HTTP {StatusCode}")]
    partial void LogHttp(int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mistral embeddings: no answer ({Error})")]
    partial void LogUnreachable(string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mistral embeddings: invalid response")]
    partial void LogInvalidResponse();
}
