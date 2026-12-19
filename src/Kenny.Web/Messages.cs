using Kenny.Core.Escl;

namespace Kenny.Web;

/// <summary>
/// UI text for the codes that services in Kenny.Core return. Kept in one place so that
/// a later localisation only touches Kenny.Web (AGENTS.md).
/// </summary>
public static class Messages
{
    public static string For(ProbeFailure failure) => failure switch
    {
        ProbeFailure.Unreachable => "Scanner not reachable.",
        ProbeFailure.Timeout => "Scanner did not answer in time.",
        ProbeFailure.InvalidResponse => "Scanner sent an answer kenny cannot read.",
        _ => failure.ToString(),
    };

    public static string For(PresetProblem problem) => problem switch
    {
        PresetProblem.NoGlass => "This scanner has no glass.",
        PresetProblem.NoDuplexFeeder => "This scanner has no duplex feeder.",
        PresetProblem.ResolutionNotSupported => "Resolution not supported.",
        PresetProblem.ColorModeNotSupported => "Colour mode not supported.",
        PresetProblem.NoUsableFormat => "No usable file format (JPEG or PDF).",
        _ => problem.ToString(),
    };

    public static string For(ScannerStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        var state = status.State switch
        {
            ScannerState.Idle => "Ready",
            ScannerState.Processing => "Busy",
            ScannerState.Stopped or ScannerState.Down => "Stopped",
            _ => "State unknown",
        };
        var feeder = status.Adf switch
        {
            AdfState.Loaded => ", paper in feeder",
            AdfState.Empty => ", feeder empty",
            AdfState.Jam => ", paper jam",
            AdfState.DoorOpen => ", feeder open",
            _ => "",
        };
        return state + feeder;
    }
}
