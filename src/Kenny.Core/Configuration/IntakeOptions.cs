namespace Kenny.Core.Configuration;

/// <summary>Optional watched-folder intake, normally mounted from a NAS share.</summary>
public sealed class IntakeOptions
{
    /// <summary>The folder watched for PDFs. Empty disables watched-folder intake.</summary>
    public string Folder { get; set; } = "";

    /// <summary>Owner of files placed at the root instead of in an account-named subfolder.</summary>
    public string DefaultAccount { get; set; } = "";

    /// <summary>How often the mount is polled; network mounts do not reliably deliver file-system events.</summary>
    public int PollSeconds { get; set; } = 10;

    /// <summary>How long a file must remain unchanged before it is claimed.</summary>
    public int SettleSeconds { get; set; } = 15;
}
