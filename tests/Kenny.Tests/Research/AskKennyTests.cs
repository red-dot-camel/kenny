using Kenny.Core;
using Kenny.Core.Access;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Research;
using Kenny.Tests.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Research;

public sealed class AskKennyTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Followups_preserve_scope_and_safe_task_records_with_mocked_AI_only()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var document = Guid.NewGuid();
        var page = Guid.NewGuid();
        var retriever = new FakeRetriever(new ResearchEvidenceSet(
        [
            new(document, page, 1, "Synthetic statement", null, "The approved amount is EUR 12.50."),
        ]));
        await using (var vocabulary = database.CreateDbContext())
        {
            vocabulary.AddRange(
                new Correspondent { Name = "Synthetic utility" },
                new DocumentType { Name = "Invoice" },
                new DocumentTag { Name = "Paid" },
                new DocumentField { Name = "Amount", Kind = DocumentFieldKind.Money });
            await vocabulary.SaveChangesAsync(Ct);
        }
        var chat = new FakeChat(
            """{"kind":"aggregate","queries":[{"text":"approved synthetic utility invoice","filters":{"fromDate":"2026-01-01","throughDate":"2026-01-31","correspondent":"Synthetic utility","type":"Invoice","tags":["Paid"],"amounts":[{"field":"Amount","minimum":10,"currency":"EUR"}]}},{"text":"approved amount on paid invoices","filters":{"fromDate":"2026-01-01","throughDate":"2026-01-31","tags":["Paid"]}}],"refinement":{"text":"synthetic utility amount","filters":{"correspondent":"Synthetic utility"}}}""",
            $$$"""
            {"status":"answered","claims":[{"text":"The approved amount is cited.","citations":[
              {"documentId":"{{{document}}}","pageId":"{{{page}}}","pageNumber":1,"quote":"EUR 12.50"}
            ]}],"calculation":null,"insufficientReason":null}
            """,
            """{"kind":"lookup","queries":[{"text":"currency of the approved amount","filters":null}],"refinement":null}""",
            $$$"""
            {"status":"answered","claims":[{"text":"The approved amount is cited.","citations":[
              {"documentId":"{{{document}}}","pageId":"{{{page}}}","pageNumber":1,"quote":"EUR 12.50"}
            ]}],"calculation":null,"insufficientReason":null}
            """);
        await using var provider = Services(database, retriever, chat);
        var service = provider.GetRequiredService<AskKenny>();
        var conversation = Guid.NewGuid();
        var workspace = new ResearchWorkspaceState
        {
            Filters = new() { Text = "approved", Limit = 25 },
            SelectedIds = [document],
        };
        var caller = new SignedInUser(7, "tester", "Tester", false, "synthetic");
        var progress = new RecordingProgress();
        var first = await service.AskAsync(
            new(conversation, "What is approved?", workspace, []), caller, progress, Ct);
        var second = await service.AskAsync(
            new(conversation, "And what currency is it?", workspace,
                [new("What is approved?", "The approved amount is cited.")]),
            caller, Ct);

        Assert.Equal(ResearchAnswerStatus.Answered, first.Status);
        Assert.Equal(ResearchAnswerStatus.Answered, second.Status);
        Assert.Equal(1, first.SearchedPages);
        Assert.Equal(1, first.UsedPages);
        Assert.Equal(
            [ResearchAnswerStage.Planning, ResearchAnswerStage.Searching, ResearchAnswerStage.Verifying],
            progress.Stages);
        Assert.Equal(3, retriever.Requests.Count);
        Assert.All(retriever.Requests, request =>
        {
            Assert.Equal(workspace.SelectedIds, request.Workspace.SelectedIds);
        });
        var planned = retriever.Requests[0];
        Assert.Equal("approved synthetic utility invoice", planned.Question);
        Assert.NotNull(planned.Workspace.Filters.CorrespondentId);
        Assert.NotNull(planned.Workspace.Filters.TypeId);
        Assert.Single(planned.Workspace.Filters.TagIds);
        Assert.Equal(new DateOnly(2026, 1, 1), planned.Workspace.Filters.FromDate);
        Assert.Equal(new DateOnly(2026, 1, 31), planned.Workspace.Filters.ThroughDate);
        var range = Assert.Single(planned.Workspace.Filters.NumericRanges);
        Assert.Equal(10m, range.Minimum);
        Assert.Equal("EUR", range.Currency);
        Assert.Equal(4, chat.Requests.Count);
        var followup = chat.Requests[3];
        Assert.Equal(["system", "user", "assistant", "user"], followup.Select(m => m.Role.ToString()));
        Assert.Contains("What is approved?", followup[1].Text, StringComparison.Ordinal);
        Assert.Contains("The approved amount is cited.", followup[2].Text, StringComparison.Ordinal);
        Assert.Contains("And what currency is it?", chat.Requests[2][1].Text, StringComparison.Ordinal);

        await using var db = database.CreateDbContext();
        var runs = await db.AiTaskRuns.OrderBy(r => r.SourcePart).ToListAsync(Ct);
        Assert.Equal(2, runs.Count);
        Assert.All(runs, run =>
        {
            Assert.Equal("research", run.Source);
            Assert.Equal(conversation.ToString("N"), run.SourceItemId);
            Assert.DoesNotContain("approved amount", run.Outcome + run.Name, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(2, run.Requests);
        });
        Assert.Empty(await db.Costs.ToListAsync(Ct));
    }

    [Fact]
    public async Task Empty_initial_queries_run_one_refinement_round()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var document = Guid.NewGuid();
        var page = Guid.NewGuid();
        var expected = new ResearchEvidenceSet(
        [
            new(document, page, 1, "Synthetic statement", null, "The approved amount is EUR 12.50."),
        ]);
        var retriever = new FakeRetriever(new ResearchEvidenceSet([]), expected);
        var chat = new FakeChat(
            """{"kind":"lookup","queries":[{"text":"initial query","filters":null}],"refinement":{"text":"broader query","filters":null}}""",
            $$$"""
            {"status":"answered","claims":[{"text":"The approved amount is cited.","citations":[
              {"documentId":"{{{document}}}","pageId":"{{{page}}}","pageNumber":1,"quote":"EUR 12.50"}
            ]}],"calculation":null,"insufficientReason":null}
            """);
        await using var provider = Services(database, retriever, chat);
        var answer = await provider.GetRequiredService<AskKenny>().AskAsync(
            new(Guid.NewGuid(), "What was approved?", new(), []),
            new SignedInUser(7, "tester", "Tester", false, "synthetic"),
            Ct);

        Assert.Equal(ResearchAnswerStatus.Answered, answer.Status);
        Assert.Equal(["initial query", "broader query"], retriever.Requests.Select(request => request.Question));
    }

    static ServiceProvider Services(
        TestDatabase database,
        IResearchEvidenceRetriever retriever,
        IChatClient chat)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(database.Connection);
        services.AddOptions<KennyOptions>().Configure(o => o.Mistral.DailyLimitUsd = 5);
        services.AddKennyCore();
        services.AddSingleton(retriever);
        services.AddSingleton(chat);
        return services.BuildServiceProvider();
    }

    sealed class FakeRetriever(params ResearchEvidenceSet[] evidence) : IResearchEvidenceRetriever
    {
        public List<(ResearchWorkspaceState Workspace, string Question, SignedInUser? Caller)> Requests { get; } = [];

        public Task<ResearchEvidenceSet> RetrieveAsync(
            ResearchWorkspaceState workspace,
            string question,
            SignedInUser? caller,
            CancellationToken cancellationToken)
        {
            Requests.Add((workspace, question, caller));
            return Task.FromResult(evidence[Math.Min(Requests.Count - 1, evidence.Length - 1)]);
        }
    }

    sealed class FakeChat(params string[] content) : IChatClient
    {
        public List<IReadOnlyList<ChatMessage>> Requests { get; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var index = Requests.Count;
            Requests.Add(messages.ToList());
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, content[index])));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceType == typeof(ChatClientMetadata)
                ? new ChatClientMetadata("mock", null, "mock")
                : serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose()
        {
        }
    }

    sealed class RecordingProgress : IProgress<ResearchAnswerStage>
    {
        public List<ResearchAnswerStage> Stages { get; } = [];

        public void Report(ResearchAnswerStage value) => Stages.Add(value);
    }
}
