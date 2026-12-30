using Kenny.Core.Ai;
using Kenny.Core.Maintenance;

namespace Kenny.Core.Documents;

/// <summary>Combines index progress with the latest safe background-worker outcome for the UI.</summary>
public sealed class DocumentEmbeddingIndexStatus(
    DocumentEmbeddingIndex index,
    OperationGate operationGate,
    TimeProvider time)
{
    readonly Lock _sync = new();
    readonly Dictionary<Guid, DateTimeOffset> _deferred = [];
    EmbeddingFailure? _failure;

    /// <summary>Reads current counts and the latest safe worker state.</summary>
    public async Task<Snapshot> GetAsync(CancellationToken cancellationToken)
    {
        var (indexed, total) = await index.ProgressAsync(cancellationToken).ConfigureAwait(false);
        if (indexed >= total)
            return new(indexed, total, DocumentEmbeddingIndexState.Complete, 0);
        if (operationGate.IsBackgroundPaused)
            return new(indexed, total, DocumentEmbeddingIndexState.Paused, 0);

        int deferred;
        EmbeddingFailure? failure;
        lock (_sync)
        {
            var now = time.GetUtcNow();
            foreach (var expired in _deferred.Where(item => item.Value <= now).Select(item => item.Key).ToArray())
                _deferred.Remove(expired);
            deferred = _deferred.Count;
            failure = _failure;
        }
        var state = failure switch
        {
            EmbeddingFailure.Budget => DocumentEmbeddingIndexState.DailyLimit,
            EmbeddingFailure.Unavailable => DocumentEmbeddingIndexState.Unavailable,
            _ when deferred > 0 => DocumentEmbeddingIndexState.Deferred,
            _ => DocumentEmbeddingIndexState.Active,
        };
        return new(indexed, total, state, deferred);
    }

    internal void Failed(EmbeddingFailure failure)
    {
        lock (_sync)
            _failure = failure;
    }

    internal void Deferred(Guid documentId, DateTimeOffset retryAt)
    {
        lock (_sync)
            _deferred[documentId] = retryAt;
    }

    internal void Indexed(Guid documentId)
    {
        lock (_sync)
        {
            _deferred.Remove(documentId);
            _failure = null;
        }
    }

    internal void Removed(Guid documentId)
    {
        lock (_sync)
            _deferred.Remove(documentId);
    }

    /// <summary>A privacy-safe snapshot of index progress and the current non-content stop reason.</summary>
    public sealed record Snapshot(
        int Indexed,
        int Total,
        DocumentEmbeddingIndexState State,
        int DeferredDocuments);
}
