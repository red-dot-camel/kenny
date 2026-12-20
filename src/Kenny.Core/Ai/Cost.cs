namespace Kenny.Core.Ai;

/// <summary>One paid request in the spending ledger: counts and estimated cost, no content.</summary>
public sealed class Cost
{
    public long Id { get; init; }
    public required string JobId { get; init; }
    public CostKind Kind { get; init; }
    public DateTimeOffset Time { get; init; }

    /// <summary>Pages for OCR, tokens for chat.</summary>
    public int Units { get; init; }

    /// <summary>Estimated cost in millionths of a US dollar, an integer so sums are exact.</summary>
    public long MicroUsd { get; init; }
}
