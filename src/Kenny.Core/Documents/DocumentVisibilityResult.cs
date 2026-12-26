namespace Kenny.Core.Documents;

/// <summary>The atomic result of changing document visibility.</summary>
public sealed record DocumentVisibilityResult(DocumentVisibilityStatus Status, int Changed = 0);
