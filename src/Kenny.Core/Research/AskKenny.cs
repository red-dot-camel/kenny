using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Documents;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Research;

/// <summary>Answers a scoped question, verifies every page citation and computes arithmetic in Kenny.</summary>
public sealed class AskKenny(
    IResearchEvidenceRetriever evidence,
    ResearchQueryPlanner planner,
    AiTaskChat tasks,
    IOptionsMonitor<KennyOptions> options)
{
    const string TaskName = "research-cited-answer";
    const string CheckVersion = "citations-1";
    const int MaxPages = 100;
    const int MaxCharacters = 100_000;

    public async Task<ResearchAnswer> AskAsync(
        AskKennyRequest request,
        SignedInUser? caller,
        CancellationToken cancellationToken) =>
        await AskAsync(request, caller, null, cancellationToken).ConfigureAwait(false);

    public async Task<ResearchAnswer> AskAsync(
        AskKennyRequest request,
        SignedInUser? caller,
        IProgress<ResearchAnswerStage>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.Validate();
        foreach (var turn in request.History)
            turn.Validate();
        if (caller is null)
            return CitedAnswerPolicy.Insufficient(
                "The visible research scope is unavailable. Sign in and try again.",
                ResearchAnswerProblem.ScopeUnavailable);
        if (!AiProvider.Enabled(options.CurrentValue.Ai.Provider))
            return new(ResearchAnswerStatus.Unavailable, [], null,
                "AI is disabled. Classic archive search remains available.",
                Problem: ResearchAnswerProblem.AiDisabled);

        var task = await tasks.StartAsync(new(
            TaskName,
            new AiTaskSource(
                Source: "research",
                SourceItemId: request.ConversationId.ToString("N"),
                SourcePart: request.History.Count + 1),
            ResearchPrompt.Version,
            CheckVersion), cancellationToken).ConfigureAwait(false);
        try
        {
            progress?.Report(ResearchAnswerStage.Planning);
            var (plan, budgetExceeded) = await planner.PlanAsync(task, request, cancellationToken).ConfigureAwait(false);
            if (budgetExceeded)
                return await CompleteAsync(task, AiTaskState.Skipped, "DailyLimit",
                    new(ResearchAnswerStatus.Unavailable, [], null,
                        "The daily AI limit has been reached. Classic search is still available.",
                        Problem: ResearchAnswerProblem.DailyLimit),
                    [], cancellationToken).ConfigureAwait(false);
            if (plan is null)
                return await CompleteAsync(task, AiTaskState.Failed, "PlanningFailed",
                    new(ResearchAnswerStatus.Unavailable, [], null,
                        "The AI provider could not plan a safe archive search. Classic search remains available.",
                        Problem: ResearchAnswerProblem.PlanningFailed),
                    [], cancellationToken).ConfigureAwait(false);

            progress?.Report(ResearchAnswerStage.Searching);
            var found = await RetrieveAsync(plan, request.Workspace, caller, cancellationToken).ConfigureAwait(false);
            if (found.TooLarge)
                return await CompleteAsync(task, AiTaskState.Skipped, "ScopeTooLarge",
                    CitedAnswerPolicy.Insufficient(
                        "This scope is too large to inspect safely. Select fewer documents and try again.",
                        ResearchAnswerProblem.ScopeTooLarge),
                    [], cancellationToken).ConfigureAwait(false);
            if (found.Pages.Count == 0)
                return await CompleteAsync(task, AiTaskState.Skipped, "NoEvidence",
                    WithStats(CitedAnswerPolicy.Insufficient(
                        "No visible page evidence matches this question and research scope.",
                        ResearchAnswerProblem.NoEvidence), found),
                    [], cancellationToken).ConfigureAwait(false);

            progress?.Report(ResearchAnswerStage.Verifying);
            var messages = new List<ChatMessage> { new(ChatRole.System, ResearchPrompt.SystemMessage) };
            foreach (var turn in request.History)
            {
                messages.Add(new(ChatRole.User, turn.Question));
                messages.Add(new(ChatRole.Assistant, turn.Answer));
            }
            messages.Add(new(ChatRole.User, ResearchPrompt.UserMessage(request.Question, found.Pages)));
            var reply = await tasks.SendAsync(task, messages, new()
            {
                ModelId = options.CurrentValue.Ai.Model,
                Temperature = (float)options.CurrentValue.Ai.Temperature,
                MaxOutputTokens = 8_192,
                ResponseFormat = ChatResponseFormat.Json,
            }, cancellationToken).ConfigureAwait(false);
            if (reply.BudgetExceeded)
                return await CompleteAsync(task, AiTaskState.Skipped, "DailyLimit",
                    new(ResearchAnswerStatus.Unavailable, [], null,
                        "The daily AI limit has been reached. Classic search is still available.",
                        Problem: ResearchAnswerProblem.DailyLimit),
                    [], cancellationToken).ConfigureAwait(false);
            var providerAnswer = reply.ProviderAnswer;
            var content = providerAnswer?.Content ?? reply.Response.Text;
            if (providerAnswer?.Failure is not null || string.IsNullOrWhiteSpace(content))
                return await CompleteAsync(task, AiTaskState.Failed, "ProviderUnavailable",
                    new(ResearchAnswerStatus.Unavailable, [], null,
                        "The AI provider is unavailable. Classic search remains available.",
                        Problem: ResearchAnswerProblem.ProviderUnavailable),
                    [], cancellationToken).ConfigureAwait(false);
            if (!CitedAnswerPolicy.TryValidate(content, found, out var answer, out var problem))
                return await CompleteAsync(task, AiTaskState.Failed, problem,
                    WithStats(CitedAnswerPolicy.Insufficient(
                        "The AI response could not be tied safely to exact document and page evidence.",
                        ResearchAnswerProblem.InvalidEvidence), found),
                    [], cancellationToken).ConfigureAwait(false);

            var checks = new List<AiTaskCheck>
            {
                new() { Check = "query-planning", Target = "question", Decision = plan.Kind.ToString() },
                new() { Check = "citations", Target = "answer", Decision = "Verified" },
            };
            if (answer.Arithmetic is not null)
                checks.Add(new() { Check = "arithmetic", Target = "answer", Decision = "Computed" });
            return await CompleteAsync(task, AiTaskState.Succeeded, answer.Status.ToString(),
                WithStats(answer, found), checks, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await tasks.CompleteAsync(task, AiTaskState.Cancelled, "Cancelled", [], CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch
        {
            await tasks.CompleteAsync(task, AiTaskState.Failed, "ProviderError", [], CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    async Task<ResearchEvidenceSet> RetrieveAsync(
        ResearchQueryPlan plan,
        ResearchWorkspaceState workspace,
        SignedInUser caller,
        CancellationToken cancellationToken)
    {
        var pages = new Dictionary<Guid, ResearchEvidence>();
        foreach (var query in plan.Queries)
        {
            var result = await RetrieveQueryAsync(query, workspace, caller, cancellationToken).ConfigureAwait(false);
            if (result is null)
                continue;
            if (result.TooLarge || !AddPages(result, pages))
                return new([], true);
        }
        if (pages.Count == 0 && plan.Refinement is not null)
        {
            var result = await RetrieveQueryAsync(
                plan.Refinement, workspace, caller, cancellationToken).ConfigureAwait(false);
            if (result?.TooLarge == true || result is not null && !AddPages(result, pages))
                return new([], true);
        }
        return new([.. pages.Values]);
    }

    async Task<ResearchEvidenceSet?> RetrieveQueryAsync(
        ResearchQuery query,
        ResearchWorkspaceState workspace,
        SignedInUser caller,
        CancellationToken cancellationToken)
    {
        var filters = Merge(workspace.Filters, query.Filters);
        if (filters is null)
            return null;
        return await evidence.RetrieveAsync(
            workspace with { Filters = filters with { Text = query.Text } },
            query.Text,
            caller,
            cancellationToken).ConfigureAwait(false);
    }

    static DocumentSearchRequest? Merge(DocumentSearchRequest scope, DocumentSearchRequest planned)
    {
        var from = Later(scope.FromDate, planned.FromDate);
        var through = Earlier(scope.ThroughDate, planned.ThroughDate);
        if (from > through)
            return null;
        return scope with
        {
            CorrespondentId = scope.CorrespondentId ?? planned.CorrespondentId,
            TypeId = scope.TypeId ?? planned.TypeId,
            TagIds = scope.TagIds.Concat(planned.TagIds).Distinct().ToArray(),
            FromDate = from,
            ThroughDate = through,
            NumericRanges = scope.NumericRanges.Concat(planned.NumericRanges).ToArray(),
            Offset = 0,
        };
    }

    static DateOnly? Later(DateOnly? left, DateOnly? right) =>
        left is null ? right : right is null ? left : left > right ? left : right;

    static DateOnly? Earlier(DateOnly? left, DateOnly? right) =>
        left is null ? right : right is null ? left : left < right ? left : right;

    static bool AddPages(ResearchEvidenceSet found, Dictionary<Guid, ResearchEvidence> pages)
    {
        foreach (var page in found.Pages)
        {
            pages.TryAdd(page.PageId, page);
            if (pages.Count > MaxPages || pages.Values.Sum(item => item.Text.Length) > MaxCharacters)
                return false;
        }
        return true;
    }

    static ResearchAnswer WithStats(ResearchAnswer answer, ResearchEvidenceSet evidence)
    {
        var searched = evidence.Pages.Select(page => page.PageId).Distinct().Count();
        var used = answer.Claims.SelectMany(claim => claim.Citations).Select(citation => citation.PageId)
            .Distinct()
            .Count();
        return answer with { SearchedPages = searched, UsedPages = used };
    }

    async Task<ResearchAnswer> CompleteAsync(
        AiTaskContext task,
        AiTaskState state,
        string outcome,
        ResearchAnswer answer,
        IReadOnlyList<AiTaskCheck> checks,
        CancellationToken cancellationToken)
    {
        await tasks.CompleteAsync(task, state, outcome, checks, cancellationToken).ConfigureAwait(false);
        return answer;
    }
}
