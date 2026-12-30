using System.Text.Json;
using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Documents;
using Kenny.Core.Maintenance;
using Kenny.Core.Ocr;
using Kenny.Tests.Data;
using Kenny.Tests.Ocr;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;

namespace Kenny.Tests.Ai;

public sealed class MistralEmbeddingGeneratorTests : IDisposable
{
    readonly TempFolder _temp = new();
    readonly MistralMock _mistral = new();

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Generator_returns_vectors_in_input_order_and_sends_only_model_options_and_inputs()
    {
        _mistral.Server.Given(Request.Create().WithPath("/v1/embeddings").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
                .WithBody("""
                    {"data":[{"index":1,"embedding":[0.2,0.3]},{"index":0,"embedding":[0.1,0.4]}],"usage":{"total_tokens":17}}
                    """));
        var client = Client(withKey: true);

        var generated = await client.GenerateAsync(
            ["Synthetic first", "Synthetic second"],
            new EmbeddingGenerationOptions { ModelId = "embedding-test", Dimensions = 2 },
            Ct);

        Assert.Equal([0.1f, 0.4f], generated[0].Vector.ToArray());
        Assert.Equal([0.2f, 0.3f], generated[1].Vector.ToArray());
        Assert.Equal(17, generated.Usage?.InputTokenCount);
        var request = Assert.Single(_mistral.Server.LogEntries).RequestMessage
            ?? throw new InvalidOperationException("No embedding request.");
        Assert.Equal("Bearer test-key", request.Headers?["Authorization"].Single());
        using var body = JsonDocument.Parse(request.Body ?? "{}");
        Assert.Equal("embedding-test", body.RootElement.GetProperty("model").GetString());
        Assert.Equal(2, body.RootElement.GetProperty("output_dimension").GetInt32());
        Assert.Equal(["Synthetic first", "Synthetic second"],
            body.RootElement.GetProperty("input").EnumerateArray().Select(value => value.GetString()).ToArray());
    }

    [Fact]
    public async Task Generator_omits_the_output_dimension_for_the_fixed_size_model()
    {
        _mistral.Server.Given(Request.Create().WithPath("/v1/embeddings").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
                .WithBody("""{"data":[{"index":0,"embedding":[0.1,0.4]}]}"""));

        var generated = await Client(withKey: true).GenerateAsync(
            ["Synthetic text"],
            new EmbeddingGenerationOptions { ModelId = "mistral-embed", Dimensions = 2 },
            Ct);

        Assert.Single(generated);
        var request = Assert.Single(_mistral.Server.LogEntries).RequestMessage
            ?? throw new InvalidOperationException("No embedding request.");
        using var body = JsonDocument.Parse(request.Body ?? "{}");
        Assert.False(body.RootElement.TryGetProperty("output_dimension", out _));
    }

    [Fact]
    public async Task Generator_does_not_call_the_provider_without_a_key()
    {
        var generated = await Client(withKey: false).GenerateAsync(["Synthetic question"], cancellationToken: Ct);

        Assert.Empty(generated);
        Assert.Empty(_mistral.Server.LogEntries);
    }

    [Theory]
    [InlineData(400, "error", EmbeddingFailure.Rejected, false)]
    [InlineData(401, "error", EmbeddingFailure.Unavailable, false)]
    [InlineData(429, "error", EmbeddingFailure.Unavailable, false)]
    [InlineData(500, "error", EmbeddingFailure.Unavailable, false)]
    [InlineData(200, "not JSON", EmbeddingFailure.Rejected, true)]
    [InlineData(200, """{"data":[{"index":1.5,"embedding":[0.2,0.3]}]}""", EmbeddingFailure.Rejected, true)]
    public async Task Failed_requests_release_only_reservations_for_known_no_work(
        int status, string body, EmbeddingFailure failure, bool reserved)
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        _mistral.Server.Given(Request.Create().WithPath("/v1/embeddings").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(status).WithHeader("Content-Type", "application/json")
                .WithBody(body));
        using var client = Client(withKey: true, out var options);
        var spending = new Spending(database, options, TimeProvider.System);
        var tasks = new AiTaskEmbeddings(client, spending, options);

        var result = await tasks.GenerateAsync(["Synthetic question"], QuerySource, Ct);

        Assert.Equal(failure, result.Failure);
        Assert.Empty(result.Vectors);
        Assert.Single(_mistral.Server.LogEntries);
        await using var db = database.CreateDbContext();
        var costs = await db.Costs.ToListAsync(Ct);
        if (reserved)
            Assert.True(Assert.Single(costs).Reserved);
        else
            Assert.Empty(costs);
    }

    [Fact]
    public async Task Timeout_is_unavailable_without_releasing_the_reservation()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        _mistral.Server.Given(Request.Create().WithPath("/v1/embeddings").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithDelay(TimeSpan.FromSeconds(2)));
        using var client = Client(withKey: true, out var options, TimeSpan.FromMilliseconds(100));
        var tasks = new AiTaskEmbeddings(client, new Spending(database, options, TimeProvider.System), options);

        var result = await tasks.GenerateAsync(["Synthetic question"], QuerySource, Ct);

        Assert.Equal(EmbeddingFailure.Unavailable, result.Failure);
        Assert.Empty(result.Vectors);
        await using var db = database.CreateDbContext();
        Assert.True(Assert.Single(await db.Costs.ToListAsync(Ct)).Reserved);
    }

    [Theory]
    [InlineData(false, DocumentEmbeddingIndexState.Unavailable)]
    [InlineData(true, DocumentEmbeddingIndexState.DailyLimit)]
    public async Task Missing_key_or_exhausted_budget_stops_the_sweep_after_one_attempt(
        bool exhausted, DocumentEmbeddingIndexState expected)
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var db = database.CreateDbContext();
        var owner = new Account
        {
            Username = "synthetic",
            NormalizedUsername = "SYNTHETIC",
            DisplayName = "Synthetic",
            SecurityStamp = "test",
        };
        db.Accounts.Add(owner);
        await db.SaveChangesAsync(Ct);
        db.Documents.AddRange(
            new Document { OwnerId = owner.Id, Title = "First", Source = "synthetic", SourceItemId = "first" },
            new Document { OwnerId = owner.Id, Title = "Second", Source = "synthetic", SourceItemId = "second" });
        await db.SaveChangesAsync(Ct);
        using var client = Client(withKey: exhausted, out var options);
        options.CurrentValue.Ai.DailyLimitUsd = exhausted ? 0 : 1;
        var budgetOptions = new Monitor(options.CurrentValue);
        var clock = TimeProvider.System;
        var tasks = new AiTaskEmbeddings(client, new Spending(database, budgetOptions, clock), options);
        var index = new DocumentEmbeddingIndex(database, tasks, clock);
        var gate = new OperationGate();
        var status = new DocumentEmbeddingIndexStatus(index, gate, clock);
        var warmer = new DocumentEmbeddingWarmer(
            index, clock, gate, NullLogger<DocumentEmbeddingWarmer>.Instance, status);

        Assert.Equal(0, await warmer.SweepAsync(Ct));

        Assert.Equal(1, budgetOptions.Reads);
        Assert.Empty(_mistral.Server.LogEntries);
        Assert.Empty(await db.Costs.ToListAsync(Ct));
        Assert.Equal(2, (await index.PendingAsync(10, Ct)).Count);
        Assert.Equal(expected, (await status.GetAsync(Ct)).State);
    }

    [Fact]
    public async Task Status_distinguishes_deferred_documents_and_a_maintenance_pause()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var db = database.CreateDbContext();
        var owner = new Account
        {
            Username = "synthetic",
            NormalizedUsername = "SYNTHETIC",
            DisplayName = "Synthetic",
            SecurityStamp = "test",
        };
        db.Add(owner);
        await db.SaveChangesAsync(Ct);
        var document = new Document
        {
            OwnerId = owner.Id,
            Title = "Synthetic",
            Source = "synthetic",
            SourceItemId = "deferred",
        };
        db.Add(document);
        await db.SaveChangesAsync(Ct);

        using var client = Client(withKey: true, out var options);
        var clock = new FixedTime(DateTimeOffset.UtcNow);
        var tasks = new AiTaskEmbeddings(client, new Spending(database, options, clock), options);
        var index = new DocumentEmbeddingIndex(database, tasks, clock);
        var gate = new OperationGate();
        var status = new DocumentEmbeddingIndexStatus(index, gate, clock);
        status.Deferred(document.Id, clock.GetUtcNow().AddMinutes(5));

        var deferred = await status.GetAsync(Ct);
        Assert.Equal(DocumentEmbeddingIndexState.Deferred, deferred.State);
        Assert.Equal(1, deferred.DeferredDocuments);

        using var pause = await gate.PauseBackgroundAsync(TimeSpan.Zero, clock, Ct);
        Assert.NotNull(pause);
        Assert.Equal(DocumentEmbeddingIndexState.Paused, (await status.GetAsync(Ct)).State);
    }

    static AiTaskSource QuerySource => new(Source: "research", SourceItemId: "embedding-query", SourcePart: 1);

    MistralEmbeddingGenerator Client(bool withKey) => Client(withKey, out _);

    MistralEmbeddingGenerator Client(bool withKey, out Monitor monitor, TimeSpan? timeout = null)
    {
        var keyFile = Path.Combine(_temp.Path, "mistral_key");
        if (withKey)
            File.WriteAllText(keyFile, "test-key\n");
        var options = new KennyOptions();
        options.Ai.KeyFile = keyFile;
        options.Ai.Embeddings.Model = "embedding-default";
        options.Ai.Embeddings.Dimensions = 2;
        monitor = new Monitor(options);
        var http = new HttpClient { BaseAddress = new Uri(_mistral.Url) };
        return new MistralEmbeddingGenerator(
            http,
            new MistralKey(monitor),
            monitor,
            new MistralTimings { ChatTimeout = timeout ?? TimeSpan.FromSeconds(5) },
            NullLogger<MistralEmbeddingGenerator>.Instance);
    }

    public void Dispose()
    {
        _mistral.Dispose();
        _temp.Dispose();
    }

    sealed class Monitor(KennyOptions value) : IOptionsMonitor<KennyOptions>
    {
        public int Reads { get; private set; }

        public KennyOptions CurrentValue
        {
            get
            {
                Reads++;
                return value;
            }
        }
        public KennyOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<KennyOptions, string?> listener) => null;
    }
}
