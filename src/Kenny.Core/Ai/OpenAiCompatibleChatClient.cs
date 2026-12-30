using System.ClientModel;
using System.ClientModel.Primitives;
using Kenny.Core.Configuration;
using Kenny.Core.Ocr;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAIChatClient = OpenAI.Chat.ChatClient;

namespace Kenny.Core.Ai;

/// <summary>Uses the Microsoft OpenAI adapter with any OpenAI-compatible chat-completions endpoint.</summary>
public sealed partial class OpenAiCompatibleChatClient(
    HttpClient http,
    MistralKey key,
    IOptionsMonitor<KennyOptions> settings,
    ILogger<OpenAiCompatibleChatClient> logger,
    bool localOnly = false) : IChatClient
{
    internal const string LocalHttpClient = "Kenny.LocalChat";

    readonly Lock _gate = new();
    IChatClient? _inner;
    string? _identity;

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var ai = settings.CurrentValue.Ai;
        var model = localOnly ? ai.Local.Model : ai.Model;
        if (localOnly != (ai.Provider == AiProvider.Local))
            return Failed(model, new ChatAnswer(null, ChatUsage.None, null, ChatFailure.Unreachable, 0));
        var endpoint = ai.Url;
        if (localOnly)
        {
            if (LocalAiOptions.ParseEndpoint(ai.Local.Endpoint) is not { } localEndpoint)
            {
                LogUnreachable("InvalidLocalEndpoint");
                return Failed(model, new ChatAnswer(null, ChatUsage.None, null, ChatFailure.Unreachable, 0));
            }
            endpoint = localEndpoint.AbsoluteUri;
        }
        var apiKey = localOnly || string.IsNullOrWhiteSpace(ai.KeyFile)
            ? null
            : await key.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (apiKey is null && !localOnly && !AiProvider.IsLocalEndpoint(endpoint))
            return Failed(model, new ChatAnswer(null, ChatUsage.None, null, ChatFailure.NoKey, 0));
        var prepared = AiChatOptions.Prepare(options, ai);
        prepared.ModelId ??= model;
        var client = Client(apiKey ?? "local", endpoint, prepared.ModelId);
        try
        {
            var response = await client.GetResponseAsync(messages, prepared, cancellationToken).ConfigureAwait(false);
            var usage = new ChatUsage(
                (int)(response.Usage?.InputTokenCount ?? 0),
                (int)(response.Usage?.OutputTokenCount ?? 0),
                0);
            var finish = response.FinishReason?.ToString();
            var text = MistralChatClient.Clean(response.Text);
            var answer = text.Length == 0
                ? new ChatAnswer(null, usage, finish, ChatFailure.NoText, 200)
                : new ChatAnswer(text, usage, finish, null, 200);
            response.Messages = [new ChatMessage(ChatRole.Assistant, text)];
            response.RawRepresentation = answer;
            return response;
        }
        catch (ClientResultException ex)
        {
            LogHttp(ex.Status);
            return Failed(prepared.ModelId, new ChatAnswer(
                null, ChatUsage.None, null, ChatFailure.Http, ex.Status));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogUnreachable("Timeout");
            return Failed(prepared.ModelId, new ChatAnswer(
                null, ChatUsage.None, null, ChatFailure.Unreachable, 0));
        }
        catch (HttpRequestException ex)
        {
            LogUnreachable(ex.HttpRequestError.ToString());
            return Failed(prepared.ModelId, new ChatAnswer(
                null, ChatUsage.None, null, ChatFailure.Unreachable, 0));
        }
        catch (System.Text.Json.JsonException)
        {
            return Failed(prepared.ModelId, new ChatAnswer(
                null, ChatUsage.None, null, ChatFailure.InvalidResponse, 200));
        }
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("OpenAI-compatible chat is requested as a complete task response.");

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceType == typeof(ChatClientMetadata))
        {
            var ai = settings.CurrentValue.Ai;
            return localOnly
                ? new ChatClientMetadata(AiProvider.Local, LocalAiOptions.ParseEndpoint(ai.Local.Endpoint), ai.Local.Model)
                : new ChatClientMetadata(AiProvider.OpenAiCompatible, new Uri(ai.Url), ai.Model);
        }
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
        lock (_gate)
            _inner?.Dispose();
        http.Dispose();
    }

    IChatClient Client(string apiKey, string endpoint, string model)
    {
        var identity = string.Join('\0', endpoint, model, apiKey);
        lock (_gate)
        {
            if (_inner is not null && _identity == identity)
                return _inner;
            var clientOptions = new OpenAIClientOptions
            {
                Endpoint = new Uri(endpoint),
                Transport = new HttpClientPipelineTransport(http),
                RetryPolicy = new ClientRetryPolicy(0),
            };
            var replacement = new OpenAIChatClient(model, new ApiKeyCredential(apiKey), clientOptions).AsIChatClient();
            _inner = replacement;
            _identity = identity;
            return replacement;
        }
    }

    static ChatResponse Failed(string model, ChatAnswer answer) => new(new ChatMessage(ChatRole.Assistant, ""))
    {
        ModelId = model,
        RawRepresentation = answer,
        Usage = new UsageDetails(),
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "OpenAI-compatible chat: HTTP {StatusCode}")]
    partial void LogHttp(int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "OpenAI-compatible chat: no answer ({Error})")]
    partial void LogUnreachable(string error);
}
