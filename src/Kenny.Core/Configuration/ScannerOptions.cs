using System.Text.Json.Serialization;
using Kenny.Core.Escl;

namespace Kenny.Core.Configuration;

public sealed class ScannerOptions
{
    public string Name { get; set; } = "";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ScannerBackend Backend { get; set; } = ScannerBackend.Escl;

    /// <summary>Base address of the scanner, such as <c>http://192.168.178.20</c>. <see cref="EsclRoot"/> is appended.</summary>
    public string Url { get; set; } = "";

    public string EsclRoot { get; set; } = "/eSCL";

    /// <summary>Optional exact SANE device name. When omitted, Kenny constructs an eSCL device URL from <see cref="Url"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SaneDevice { get; set; }

    /// <summary>The capabilities discovered on the last successful setup probe, if any.</summary>
    public ScannerCapabilities? Capabilities { get; set; }
}
