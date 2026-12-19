namespace Kenny.Core.Configuration;

public sealed class JobsOptions
{
    /// <summary>One private folder per job lives here (page images, PDF, OCR text, AI result).</summary>
    public string Folder { get; set; } = "/data/jobs";

    /// <summary>SQLite file with job state and metadata.</summary>
    public string Database { get; set; } = "/data/kenny.db";

    /// <summary>Unfinished jobs are deleted after this many days (decision 16).</summary>
    public int RetentionDays { get; set; } = 14;
}
