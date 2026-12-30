namespace Kenny.Core.Documents;

/// <summary>The visible state of background embedding indexing.</summary>
public enum DocumentEmbeddingIndexState
{
    Active,
    Complete,
    Paused,
    DailyLimit,
    Unavailable,
    Deferred,
}
