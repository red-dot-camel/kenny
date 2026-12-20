namespace Kenny.Core.Configuration;

public sealed class JobsOptions
{
    /// <summary>One private folder per job lives here (page images, PDF, OCR text, AI result).</summary>
    public string Folder { get; set; } = "/data/jobs";

    /// <summary>Unfinished jobs are deleted after this many days (decision 16).</summary>
    public int RetentionDays { get; set; } = 14;
}
