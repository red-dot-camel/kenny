using Kenny.Core.Documents;

namespace Kenny.Core.Research;

/// <summary>One retrieval attempt in an Ask Kenny query plan.</summary>
public sealed record ResearchQuery(string Text, DocumentSearchRequest Filters);
