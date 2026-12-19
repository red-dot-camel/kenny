using Kenny.Core.Escl;
using Kenny.Core.Jobs;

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

    public static string For(ScanProblem problem) => problem switch
    {
        ScanProblem.Unreachable => "Scanner not reachable.",
        ScanProblem.Busy => "Scanner busy. Try again in a moment.",
        ScanProblem.NotReady => "Scanner not ready. Check its display.",
        ScanProblem.FeederEmpty => "Feeder empty. Put the sheets in and scan again.",
        ScanProblem.PaperJam => "Paper jam. The pages so far are kept; clear the jam and scan the remaining sheets.",
        ScanProblem.DoorOpen => "Feeder open. Close it and scan again.",
        ScanProblem.Aborted => "The scanner stopped the scan. The pages so far are kept.",
        ScanProblem.PageTimeout => "No page arrived in time; the scan was stopped. The pages so far are kept.",
        ScanProblem.NoPage => "The scanner delivered no page.",
        ScanProblem.Refused => "The scanner refused the scan settings.",
        ScanProblem.InvalidResponse => "Scanner sent an answer kenny cannot read.",
        ScanProblem.Cancelled => "Scan cancelled.",
        ScanProblem.Interrupted => "kenny restarted during the scan. The pages so far are kept.",
        ScanProblem.Error => "Something went wrong in kenny. The log has the details.",
        _ => problem.ToString(),
    };

    public static string For(JobCommandResult result) => result switch
    {
        JobCommandResult.Accepted => "Done.",
        JobCommandResult.NotFound => "This job no longer exists.",
        JobCommandResult.UnknownScanner => "This scanner is no longer configured.",
        JobCommandResult.UnknownPreset => "This preset is no longer configured.",
        JobCommandResult.ScanRunning => "A scan is still running.",
        JobCommandResult.WrongState => "The job has moved on; this is no longer possible.",
        JobCommandResult.NoPages => "Scan at least one page first.",
        JobCommandResult.NothingToRescan => "There is no page to rescan.",
        _ => result.ToString(),
    };

    public static string For(JobState state) => state switch
    {
        JobState.Scanning => "Scanning",
        JobState.Processing => "Processing",
        JobState.Review => "Ready for review",
        JobState.Uploading => "Uploading",
        JobState.Finishing => "Finishing",
        JobState.Done => "Done",
        JobState.Failed => "Failed",
        JobState.Cancelled => "Cancelled",
        _ => state.ToString(),
    };
}
