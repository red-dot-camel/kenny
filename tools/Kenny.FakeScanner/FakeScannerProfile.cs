namespace Kenny.FakeScanner;

/// <summary>
/// What the simulated scanner offers, bound from the configuration section <c>FakeScanner</c>.
/// The defaults describe a device with glass and duplex feeder, so both default presets can be exercised.
/// The HP LaserJet Pro MFP 3102fdw has no duplex feeder: <c>--FakeScanner:Duplex=false</c> (real answer in tests/Kenny.Tests/Escl/Fixtures).
/// </summary>
public sealed class FakeScannerProfile
{
    public const string Section = "FakeScanner";

    public string MakeAndModel { get; set; } = "kenny Fake Scanner";
    public bool Platen { get; set; } = true;
    public bool Adf { get; set; } = true;
    public bool Duplex { get; set; } = true;

    /// <summary>Announce duplex as an ADF option instead of separate duplex capabilities, as some devices do.</summary>
    public bool DuplexAsOption { get; set; }

    // Collections are null by default: the configuration binder appends to non-empty defaults instead of replacing them.
    public IList<int>? Resolutions { get; init; }
    public IList<string>? ColorModes { get; init; }
    public IList<string>? Formats { get; init; }

    /// <summary>PWG state reported by ScannerStatus: Idle, Processing, Stopped, …</summary>
    public string State { get; set; } = "Idle";

    /// <summary>Feeder state reported by ScannerStatus: ScannerAdfLoaded, ScannerAdfEmpty, ScannerAdfJam, …</summary>
    public string AdfState { get; set; } = "ScannerAdfLoaded";

    public IEnumerable<int> ResolutionsOrDefault => Resolutions is { Count: > 0 } r ? r : [100, 200, 300, 600];
    public IEnumerable<string> ColorModesOrDefault => ColorModes is { Count: > 0 } c ? c : ["BlackAndWhite1", "Grayscale8", "RGB24"];
    public IEnumerable<string> FormatsOrDefault => Formats is { Count: > 0 } f ? f : ["application/pdf", "image/jpeg"];
}
