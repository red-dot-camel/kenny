using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Settings;

/// <summary>Verifies saved chat settings without sending archive content or bypassing the spending limit.</summary>
public sealed class AiConnectionCheck(
    AiSettings settings,
    IOptionsMonitor<KennyOptions> options,
    AiTaskChat chat)
{
    public async Task<AiConnectionStatus> CheckAsync(
        SignedInUser? caller, AiSettingsState expected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expected);
        var ai = options.CurrentValue.Ai;
        var current = await settings.ReadAsync(caller, cancellationToken).ConfigureAwait(false);
        if (current is null)
            return AiConnectionStatus.AdminRequired;
        if (current != expected || !ReferenceEquals(ai, options.CurrentValue.Ai))
            return AiConnectionStatus.SettingsChanged;
        if (!AiProvider.Enabled(ai.Provider))
            return AiConnectionStatus.Disabled;

        var task = await chat.StartAsync(new AiTaskDefinition(
            "connection-check", AiTaskSource.ForSource("settings", "ai", 1), 1, "reply-1"),
            cancellationToken).ConfigureAwait(false);
        var status = AiConnectionStatus.Failed;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            if (!ReferenceEquals(ai, options.CurrentValue.Ai))
                status = AiConnectionStatus.SettingsChanged;
            else
            {
                var reply = await chat.SendAsync(task, [new ChatMessage(ChatRole.User, "Reply with OK only.")],
                    new ChatOptions { MaxOutputTokens = 256 }, timeout.Token).ConfigureAwait(false);
                status = Status(reply);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            status = AiConnectionStatus.Unreachable;
        }
        finally
        {
            var state = status switch
            {
                AiConnectionStatus.Connected => AiTaskState.Succeeded,
                AiConnectionStatus.DailyLimit or AiConnectionStatus.NoKey or AiConnectionStatus.SettingsChanged => AiTaskState.Skipped,
                _ => cancellationToken.IsCancellationRequested ? AiTaskState.Cancelled : AiTaskState.Failed,
            };
            await chat.CompleteAsync(task, state, status.ToString(), [], CancellationToken.None).ConfigureAwait(false);
        }

        return ReferenceEquals(ai, options.CurrentValue.Ai) ? status : AiConnectionStatus.SettingsChanged;
    }

    static AiConnectionStatus Status(AiChatReply reply) => reply switch
    {
        { BudgetExceeded: true } => AiConnectionStatus.DailyLimit,
        { ProviderAnswer.Failure: ChatFailure.NoKey } => AiConnectionStatus.NoKey,
        { ProviderAnswer: { Failure: ChatFailure.Http, StatusCode: 401 or 403 } } => AiConnectionStatus.RejectedKey,
        { ProviderAnswer: { Failure: ChatFailure.Http, StatusCode: 404 } } => AiConnectionStatus.ModelNotFound,
        { ProviderAnswer.Failure: ChatFailure.Unreachable } => AiConnectionStatus.Unreachable,
        { ProviderAnswer.Failure: ChatFailure.NoText or ChatFailure.InvalidResponse } => AiConnectionStatus.InvalidReply,
        { ProviderAnswer.Failure: not null } => AiConnectionStatus.Failed,
        _ => string.IsNullOrWhiteSpace(reply.Response.Text) ? AiConnectionStatus.InvalidReply : AiConnectionStatus.Connected,
    };
}
