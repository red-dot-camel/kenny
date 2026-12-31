using System.Runtime.CompilerServices;
using Kenny.Core.Configuration;
using Kenny.Core.Settings;
using Microsoft.JSInterop;

namespace Kenny.Web;

/// <summary>Shares a synthetic result within a browser tab without storing provider configuration.</summary>
public sealed partial class AiProbeHistory(IJSRuntime browser, ILogger<AiProbeHistory> logger)
{
    const string Key = "kenny.ai-chat-check";
    static readonly ConditionalWeakTable<KennyOptions, Revision> Revisions = new();

    public async Task<AiConnectionStatus?> ReadAsync(KennyOptions options)
    {
        string? value;
        try
        {
            value = await browser.InvokeAsync<string?>("sessionStorage.getItem", Key).ConfigureAwait(false);
        }
        catch (JSException)
        {
            LogUnavailable();
            return null;
        }
        if (value?.Split(':') is not [var stamp, var result] || !Enum.TryParse<AiConnectionStatus>(result, out var status)
            || !CanShare(status))
            return null;
        return stamp == Stamp(options) ? status : AiConnectionStatus.SettingsChanged;
    }

    public async Task RememberAsync(KennyOptions options, AiConnectionStatus status)
    {
        if (!CanShare(status))
            return;
        try
        {
            await browser.InvokeVoidAsync("sessionStorage.setItem", Key, $"{Stamp(options)}:{status}").ConfigureAwait(false);
        }
        catch (JSException)
        {
            LogUnavailable();
        }
    }

    static string Stamp(KennyOptions options) => Revisions.GetValue(options, static _ => new()).Value;
    static bool CanShare(AiConnectionStatus status) => status is AiConnectionStatus.Connected or AiConnectionStatus.NoKey
        or AiConnectionStatus.RejectedKey or AiConnectionStatus.ModelNotFound or AiConnectionStatus.DailyLimit
        or AiConnectionStatus.Unreachable or AiConnectionStatus.InvalidReply or AiConnectionStatus.Failed;

    sealed class Revision
    {
        public string Value { get; } = Guid.NewGuid().ToString("N");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Browser session storage is unavailable for the chat connection check status.")]
    partial void LogUnavailable();
}
