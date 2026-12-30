using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Ai;

/// <summary>
/// Runs provider-neutral chat requests through <see cref="IChatClient"/>. A logical task owns all attempts, safe check
/// decisions and costs. This service has no OCR capability and stores no prompt or reply content.
/// </summary>
public sealed class AiTaskChat(
    IChatClient chat,
    IDbContextFactory<KennyDb> databases,
    Spending spending,
    IOptionsMonitor<KennyOptions> options,
    TimeProvider time)
{
    static readonly ChatClientMetadata Unnamed = new("local", null, "none");
    /// <summary>Starts one task record before any paid request is sent.</summary>
    public async Task<AiTaskContext> StartAsync(AiTaskDefinition definition, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition.Validate();
        var metadata = Metadata(CurrentClient());
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var run = new AiTaskRun
        {
            Name = definition.Name,
            JobId = definition.Source.JobId,
            DocumentId = definition.Source.DocumentId,
            Source = definition.Source.Source,
            SourceItemId = definition.Source.SourceItemId,
            SourcePart = definition.Source.SourcePart,
            Provider = metadata.ProviderName ?? Unnamed.ProviderName!,
            Model = metadata.DefaultModelId ?? Unnamed.DefaultModelId!,
            PromptVersion = definition.PromptVersion,
            CheckVersion = definition.CheckVersion,
            State = AiTaskState.Running,
            Started = time.GetUtcNow(),
        };
        db.AiTaskRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new AiTaskContext(run.Id, definition, run.Provider);
    }

    /// <summary>Sends one attempt with an atomic shared-budget reservation and records usage for the task.</summary>
    public async Task<AiChatReply> SendAsync(
        AiTaskContext task,
        IEnumerable<ChatMessage> messages,
        ChatOptions chatOptions,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(chatOptions);
        var client = CurrentClient();
        var ai = options.CurrentValue.Ai;
        var metadata = Metadata(client);
        var provider = metadata.ProviderName ?? Unnamed.ProviderName!;
        // Never send a retry to a different provider after an administrator switches modes.
        if (!string.Equals(task.Provider, provider, StringComparison.Ordinal)
            || (chat is ConfiguredChatClient && !string.Equals(ai.Provider, provider, StringComparison.Ordinal)))
            return new AiChatReply(new ChatResponse(), new ChatAnswer(null, ChatUsage.None, null, ChatFailure.Unreachable, 0), false, 0);

        var input = messages.ToList();
        chatOptions = AiChatOptions.Prepare(chatOptions, ai);
        var model = chatOptions.ModelId ?? metadata.DefaultModelId ?? Unnamed.DefaultModelId!;
        var estimate = Price(ai, provider, input.Sum(m => m.Text.Length) / 3, chatOptions.MaxOutputTokens ?? 0);
        SpendingReservation? reservation = null;
        if (estimate > 0)
        {
            reservation = await spending.ReserveAsync(
                task.Definition.Source,
                task.RunId,
                provider,
                model,
                CostKind.Chat,
                EstimatedUnits(input, chatOptions.MaxOutputTokens ?? 0),
                estimate,
                cancellationToken).ConfigureAwait(false);
            if (reservation is null)
                return new AiChatReply(new ChatResponse(), null, true, 0);
        }

        try
        {
            var response = await client.GetResponseAsync(input, chatOptions, cancellationToken).ConfigureAwait(false);
            var answer = response.RawRepresentation as ChatAnswer;
            var promptTokens = (int)(response.Usage?.InputTokenCount ?? answer?.Usage.PromptTokens ?? 0);
            var completionTokens = (int)(response.Usage?.OutputTokenCount ?? answer?.Usage.CompletionTokens ?? 0);
            var cost = Price(ai, provider, promptTokens, completionTokens);
            var outcomeUnknown = answer?.Failure is ChatFailure.Unreachable or ChatFailure.InvalidResponse;
            if (reservation is not null && (promptTokens + completionTokens > 0 || !outcomeUnknown))
                await spending.SettleAsync(reservation, promptTokens + completionTokens, cost, cancellationToken).ConfigureAwait(false);
            task.Requests++;
            task.PromptTokens += promptTokens;
            task.CompletionTokens += completionTokens;
            task.MicroUsd += (long)Math.Ceiling(cost * 1_000_000m);
            return new AiChatReply(response, answer, false, cost);
        }
        catch
        {
            // The provider may have accepted the request, so an unexpected failure keeps the reservation as a conservative
            // charge rather than reopening the budget for work that might have cost money.
            throw;
        }
    }

    /// <summary>Completes the logical task and stores only non-content check decisions.</summary>
    public async Task CompleteAsync(
        AiTaskContext task,
        AiTaskState state,
        string outcome,
        IReadOnlyList<AiTaskCheck> checks,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentException.ThrowIfNullOrWhiteSpace(outcome);
        ArgumentNullException.ThrowIfNull(checks);
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var run = await db.AiTaskRuns.SingleAsync(r => r.Id == task.RunId, cancellationToken).ConfigureAwait(false);
        run.State = state;
        run.Outcome = outcome;
        run.Requests = task.Requests;
        run.PromptTokens = task.PromptTokens;
        run.CompletionTokens = task.CompletionTokens;
        run.MicroUsd = await db.Costs.Where(c => c.TaskRunId == task.RunId).SumAsync(c => c.MicroUsd, cancellationToken).ConfigureAwait(false);
        run.Completed = time.GetUtcNow();
        foreach (var check in checks)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(check.Check);
            ArgumentException.ThrowIfNullOrWhiteSpace(check.Target);
            ArgumentException.ThrowIfNullOrWhiteSpace(check.Decision);
            if (check.Check.Length > 64 || check.Target.Length > 256 || check.Decision.Length > 64 || check.Reason?.Length > 64)
                throw new ArgumentException("An AI check decision is too long.", nameof(checks));
            run.Checks.Add(new AiTaskCheck
            {
                Check = check.Check,
                Target = check.Target,
                Decision = check.Decision,
                Reason = check.Reason,
            });
        }
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    IChatClient CurrentClient() => chat is ConfiguredChatClient configured ? configured.Current : chat;

    static ChatClientMetadata Metadata(IChatClient client) => client.GetService<ChatClientMetadata>() ?? Unnamed;

    static int EstimatedUnits(IReadOnlyList<ChatMessage> messages, int maxOutputTokens) =>
        messages.Sum(m => m.Text.Length) / 3 + maxOutputTokens;

    static decimal Price(AiOptions ai, string provider, int promptTokens, int completionTokens) =>
        string.Equals(provider, ai.Provider, StringComparison.OrdinalIgnoreCase)
        && !AiProvider.IsLocal(ai.Provider, ai.Url)
            ? (promptTokens * ai.ChatInputPricePerMillionUsd + completionTokens * ai.ChatOutputPricePerMillionUsd) / 1_000_000m
            : 0;
}
