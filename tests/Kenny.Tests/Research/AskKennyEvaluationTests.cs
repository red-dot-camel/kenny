using System.Text.Json;
using System.Text.Json.Nodes;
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

public sealed class AskKennyEvaluationTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Synthetic_questions_measure_chunk_and_page_recall_and_answer_correctness()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var fixture = await SeedAsync(database);
        Assert.Equal(30, fixture.Cases.Count);
        var pageRetriever = new HybridResearchEvidenceRetriever(
            new DocumentSearch(database), new DocumentReader(database));
        var chunkMetrics = await RecallAsync(pageRetriever, fixture, selected: false);
        var pageMetrics = await RecallAsync(pageRetriever, fixture, selected: true);

        Assert.True(chunkMetrics.RecallAt5 >= 0.95, $"Chunk recall@5 was {chunkMetrics.RecallAt5:P1}");
        Assert.True(chunkMetrics.RecallAt10 >= pageMetrics.RecallAt10,
            $"Chunk recall@10 {chunkMetrics.RecallAt10:P1} was worse than page recall@10 {pageMetrics.RecallAt10:P1}");

        var chat = new EvaluationChat(fixture);
        await using var provider = Services(database, chat);
        var kenny = provider.GetRequiredService<AskKenny>();
        var correct = 0;
        foreach (var test in fixture.Cases)
        {
            var answer = await kenny.AskAsync(
                new(Guid.NewGuid(), test.Question, new(), test.FollowUp),
                Caller,
                Ct);
            if (IsCorrect(test, answer, fixture.Documents))
                correct++;
        }
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"chunk recall@5 {chunkMetrics.RecallAt5:P1}; chunk recall@10 {chunkMetrics.RecallAt10:P1}; " +
            $"page recall@5 {pageMetrics.RecallAt5:P1}; page recall@10 {pageMetrics.RecallAt10:P1}; " +
            $"answer correctness {correct}/{fixture.Cases.Count}");
        Assert.Equal(fixture.Cases.Count, correct);
    }

    [Fact]
    public async Task Evaluation_excludes_private_and_trashed_documents_without_embeddings()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var fixture = await SeedAsync(database);
        var retriever = new HybridResearchEvidenceRetriever(
            new DocumentSearch(database), new DocumentReader(database));

        var privateEvidence = await retriever.RetrieveAsync(
            new(), "confidential electricity invoice", Caller, Ct);
        var trashedEvidence = await retriever.RetrieveAsync(
            new(), "cancelled electricity invoice", Caller, Ct);
        var fallback = await retriever.RetrieveAsync(
            new(), "electricity invoice 2025", Caller, Ct);

        Assert.DoesNotContain(privateEvidence.Pages, page => page.DocumentId == fixture.Documents["private-energy"]);
        Assert.DoesNotContain(trashedEvidence.Pages, page => page.DocumentId == fixture.Documents["trashed-energy"]);
        Assert.Contains(fallback.Pages, page => page.DocumentId == fixture.Documents["energy-2025"]);
    }

    [Fact]
    public async Task Evaluation_rejects_a_model_citation_that_is_not_exact_evidence()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var fixture = await SeedAsync(database);
        var test = fixture.Cases[0];
        await using var provider = Services(database, new EvaluationChat(fixture, inventCitation: true));

        var answer = await provider.GetRequiredService<AskKenny>().AskAsync(
            new(Guid.NewGuid(), test.Question, new(), []),
            Caller,
            Ct);

        Assert.Equal(ResearchAnswerStatus.InsufficientEvidence, answer.Status);
        Assert.Equal(ResearchAnswerProblem.InvalidEvidence, answer.Problem);
        Assert.Contains("could not be tied safely", answer.Explanation, StringComparison.Ordinal);
    }

    static async Task<AskKennyEvaluationFixture> SeedAsync(TestDatabase database)
    {
        await using var db = database.CreateDbContext();
        var owner = new Account
        {
            Id = 42,
            Username = "evaluation",
            NormalizedUsername = "EVALUATION",
            DisplayName = "Evaluation",
            SecurityStamp = "evaluation",
        };
        var other = new Account
        {
            Id = 43,
            Username = "other",
            NormalizedUsername = "OTHER",
            DisplayName = "Other",
            SecurityStamp = "other",
        };
        db.Accounts.AddRange(owner, other);
        var documents = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var visible = new List<Guid>();
        foreach (var item in AskKennyEvaluationData.Documents)
        {
            var document = new Document
            {
                OwnerId = item.Private ? other.Id : owner.Id,
                Source = "synthetic-evaluation",
                SourceItemId = item.Key,
                Title = item.Title,
                DocumentDate = item.Date,
                TrashedAt = item.Trashed ? DateTimeOffset.UnixEpoch : null,
            };
            var page = new DocumentPage { Number = 1, SourceNumber = 1 };
            page.Texts.Add(new DocumentPageText { Engine = PageTextEngine.Embedded, Text = item.Text });
            document.Pages.Add(page);
            db.Documents.Add(document);
            documents[item.Key] = document.Id;
            if (!item.Private && !item.Trashed)
                visible.Add(document.Id);
        }
        await db.SaveChangesAsync(Ct);
        return new(documents, visible, AskKennyEvaluationData.Cases);
    }

    static async Task<RecallMetrics> RecallAsync(
        HybridResearchEvidenceRetriever retriever,
        AskKennyEvaluationFixture fixture,
        bool selected)
    {
        var answerable = fixture.Cases.Where(test => !test.IsNegative).ToArray();
        var scores5 = new List<double>();
        var scores10 = new List<double>();
        foreach (var test in answerable)
        {
            var workspace = selected ? new ResearchWorkspaceState { SelectedIds = fixture.VisibleDocuments } : new();
            var evidence = await retriever.RetrieveAsync(workspace, test.Search, Caller, Ct);
            var expected = test.Evidence.Select(item => fixture.Documents[item.Document]).ToHashSet();
            scores5.Add(RecallAt(evidence, expected, 5));
            scores10.Add(RecallAt(evidence, expected, 10));
        }
        return new(scores5.Average(), scores10.Average());
    }

    static double RecallAt(ResearchEvidenceSet evidence, HashSet<Guid> expected, int depth)
    {
        var found = evidence.Pages.Select(page => page.DocumentId).Distinct().Take(depth).ToHashSet();
        return expected.Count == 0 ? 1 : expected.Count(found.Contains) / (double)expected.Count;
    }

    static bool IsCorrect(
        AskEvaluationCase test,
        ResearchAnswer answer,
        IReadOnlyDictionary<string, Guid> documents)
    {
        if (test.IsNegative)
            return answer.Status == ResearchAnswerStatus.InsufficientEvidence && answer.Claims.Count == 0;
        if (answer.Status != ResearchAnswerStatus.Answered)
            return false;
        var expected = test.Evidence.Select(item => documents[item.Document]).ToHashSet();
        var cited = answer.Claims.SelectMany(claim => claim.Citations).Select(citation => citation.DocumentId).ToHashSet();
        if (!expected.SetEquals(cited))
            return false;
        if (test.Arithmetic is null)
            return answer.Arithmetic is null;
        return answer.Arithmetic?.Operation == test.Arithmetic && answer.Arithmetic.Value == test.ExpectedValue;
    }

    static ServiceProvider Services(TestDatabase database, IChatClient chat)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(database.Connection);
        services.AddOptions<KennyOptions>().Configure(options => options.Mistral.DailyLimitUsd = 5);
        services.AddKennyCore();
        services.AddSingleton(chat);
        return services.BuildServiceProvider();
    }

    static SignedInUser Caller =>
        new(42, "evaluation", "Evaluation", false, "evaluation");

    sealed record RecallMetrics(double RecallAt5, double RecallAt10);

    sealed class EvaluationChat(AskKennyEvaluationFixture fixture, bool inventCitation = false) : IChatClient
    {
        static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var input = messages.ToList();
            var isPlan = input[0].Text.Contains("retrieval plan", StringComparison.OrdinalIgnoreCase);
            var response = isPlan ? Plan(input) : Answer(input);
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, response)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceType == typeof(ChatClientMetadata)
                ? new ChatClientMetadata("evaluation", null, "synthetic")
                : serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose()
        {
        }

        string Plan(IReadOnlyList<ChatMessage> messages)
        {
            using var prompt = JsonDocument.Parse(messages[^1].Text);
            var question = prompt.RootElement.GetProperty("question").GetString() ?? "";
            var test = fixture.Cases.Single(item => item.Question == question);
            return JsonSerializer.Serialize(new
            {
                kind = test.Kind.ToString().ToLowerInvariant(),
                queries = new[] { new { text = test.Search, filters = (object?)null } },
                refinement = (object?)null,
            }, Json);
        }

        string Answer(IReadOnlyList<ChatMessage> messages)
        {
            using var prompt = JsonDocument.Parse(messages[^1].Text);
            var question = prompt.RootElement.GetProperty("question").GetString() ?? "";
            var test = fixture.Cases.Single(item => item.Question == question);
            var evidence = prompt.RootElement.GetProperty("evidence").EnumerateArray()
                .Select(ReadEvidence)
                .ToList();
            var found = test.Evidence.Select(item =>
                evidence.FirstOrDefault(page =>
                    page.DocumentId == fixture.Documents[item.Document] && page.Text.Contains(item.Quote, StringComparison.Ordinal)))
                .ToArray();
            if (test.IsNegative || found.Any(page => page is null))
            {
                return JsonSerializer.Serialize(new
                {
                    status = "insufficient",
                    claims = Array.Empty<object>(),
                    calculation = (object?)null,
                    insufficientReason = "The visible evidence does not support this question.",
                }, Json);
            }

            var citations = test.Evidence.Zip(found, (expected, page) => Citation(expected, page!, inventCitation)).ToArray();
            object? calculation = null;
            if (test.Arithmetic is { } operation)
            {
                var operands = test.Evidence.Zip(found, (expected, page) => new
                {
                    literal = expected.Quote,
                    value = expected.Value,
                    currency = expected.Currency,
                    citation = Citation(expected, page!, inventCitation),
                }).ToArray();
                calculation = new
                {
                    operation = operation.ToString().ToLowerInvariant(),
                    operands,
                };
            }
            return JsonSerializer.Serialize(new
            {
                status = "answered",
                claims = new[]
                {
                    new
                    {
                        text = test.Arithmetic is null
                            ? "The visible evidence answers the question."
                            : "The arithmetic is based only on exact cited amounts.",
                        citations,
                    },
                },
                calculation,
                insufficientReason = (string?)null,
            }, Json);
        }

        static Evidence ReadEvidence(JsonElement item) => new(
            item.GetProperty("documentId").GetGuid(),
            item.GetProperty("pageId").GetGuid(),
            item.GetProperty("pageNumber").GetInt32(),
            item.GetProperty("text").GetString() ?? "");

        static JsonObject Citation(AskEvaluationCitation expected, Evidence page, bool invent) =>
            new()
            {
                ["documentId"] = page.DocumentId,
                ["pageId"] = page.PageId,
                ["pageNumber"] = page.PageNumber,
                ["quote"] = invent ? "This quotation is not in the evidence." : expected.Quote,
            };

        sealed record Evidence(Guid DocumentId, Guid PageId, int PageNumber, string Text);
    }
}
