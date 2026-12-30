namespace Kenny.Core.Settings;

/// <summary>Safe outcomes of checking the configured chat provider.</summary>
public enum AiConnectionStatus
{
    Connected,
    Disabled,
    AdminRequired,
    SettingsChanged,
    NoKey,
    RejectedKey,
    ModelNotFound,
    DailyLimit,
    Unreachable,
    InvalidReply,
    Failed,
}
