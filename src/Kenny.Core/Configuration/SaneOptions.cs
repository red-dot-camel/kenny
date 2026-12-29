namespace Kenny.Core.Configuration;

public sealed class SaneOptions
{
    public string Command { get; set; } = "scanimage";
    public int TimeoutSeconds { get; set; } = 600;
}
