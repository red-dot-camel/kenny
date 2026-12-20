namespace Kenny.Core.Ai;

/// <summary>Identifies the job, document or external source an AI task belongs to without carrying content.</summary>
public sealed record AiTaskSource(
    string? JobId = null,
    Guid? DocumentId = null,
    string? Source = null,
    string? SourceItemId = null,
    int? SourcePart = null)
{
    public static AiTaskSource ForJob(string jobId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        return new AiTaskSource(JobId: jobId);
    }

    public static AiTaskSource ForDocument(Guid documentId) =>
        documentId == Guid.Empty ? throw new ArgumentException("The document ID is empty.", nameof(documentId)) : new AiTaskSource(DocumentId: documentId);
}
