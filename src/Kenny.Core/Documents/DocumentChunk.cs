using Pgvector;

namespace Kenny.Core.Documents;

/// <summary>A model-specific vector for one passage of a page text. The passage is a range, not a copy of the text.</summary>
public sealed class DocumentChunk
{
    public long Id { get; init; }
    public required Guid DocumentId { get; init; }
    public required Guid PageId { get; init; }
    public required string Engine { get; init; }
    public required int ChunkIndex { get; init; }
    public required int Start { get; init; }
    public required int Length { get; init; }
    public required string Model { get; init; }
    public int DocumentRevision { get; init; }
    public required Vector Vector { get; init; }
    public DateTimeOffset IndexedAt { get; init; }
}
