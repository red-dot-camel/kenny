using Kenny.Core.Configuration;
using Microsoft.Extensions.AI;

namespace Kenny.Core.Ai;

/// <summary>A chat adapter for explicitly disabled AI, so application startup does not require a provider.</summary>
public sealed class DisabledChatClient : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("AI is disabled by Kenny:Ai:Provider=None.");

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("AI is disabled by Kenny:Ai:Provider=None.");

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceType == typeof(ChatClientMetadata))
            return new ChatClientMetadata(AiProvider.None, null, AiProvider.None);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
    }
}
