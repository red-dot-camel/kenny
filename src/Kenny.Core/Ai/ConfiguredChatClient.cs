using Microsoft.Extensions.AI;

namespace Kenny.Core.Ai;

/// <summary>Routes calls to the current provider even when the caller is a long-lived service.</summary>
internal sealed class ConfiguredChatClient(Func<IChatClient> select) : IChatClient
{
    internal IChatClient Current => select();

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Current.GetResponseAsync(messages, options, cancellationToken);

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Current.GetStreamingResponseAsync(messages, options, cancellationToken);

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        Current.GetService(serviceType, serviceKey);

    public void Dispose()
    {
        // The container owns the provider clients.
    }
}
