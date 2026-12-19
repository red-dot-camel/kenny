namespace Kenny.Core.Configuration;

public sealed class PaperlessOptions
{
    /// <summary>Paperless API base address, normally the container inside the Docker network.</summary>
    public string Url { get; set; } = "http://webserver:8000";

    /// <summary>Host header sent to Paperless. <c>localhost</c> is always accepted, also when PAPERLESS_URL limits host names.</summary>
    public string HostHeader { get; set; } = "localhost";

    /// <summary>File holding the API token of the Paperless user <c>kenny</c>; never the token itself.</summary>
    public string TokenFile { get; set; } = "/run/secrets/paperless_token";

    /// <summary>Only members of this Paperless group may sign in (decision 14). Required.</summary>
    public string SignInGroup { get; set; } = "kenny-users";

    /// <summary>Addresses of development Paperless instances. With <see cref="OcrOptions.TestDocumentsOnly"/> kenny uploads only there.</summary>
    public IList<string> TestTargets { get; init; } = [];
}
