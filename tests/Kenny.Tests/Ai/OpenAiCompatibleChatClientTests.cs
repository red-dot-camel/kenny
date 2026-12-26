using System.Text.Json;
using Kenny.Core;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace Kenny.Tests.Ai;

public sealed class OpenAiCompatibleChatClientTests : IDisposable
{
    readonly WireMockServer _server = WireMockServer.Start();

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Custom_local_endpoint_omits_unsupported_request_capabilities()
    {
        _server.Given(Request.Create().WithPath("/v1/chat/completions").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
                .WithBody("""
                    {"choices":[{"message":{"role":"assistant","content":"{\"tags\":[]}"},"finish_reason":"stop"}],"usage":{"prompt_tokens":10,"completion_tokens":5,"total_tokens":15}}
                    """));
        using var provider = Services(options =>
        {
            options.Url = _server.Url + "/v1";
            options.Model = "local-model";
            options.KeyFile = "";
            options.SupportsTemperature = false;
            options.SupportsJsonObject = false;
            options.SupportsReasoningEffort = false;
        });
        var client = new OpenAiCompatibleChatClient(
            new HttpClient(),
            new Kenny.Core.Ocr.MistralKey(provider.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<KennyOptions>>()),
            provider.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<KennyOptions>>(),
            NullLogger<OpenAiCompatibleChatClient>.Instance);

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            new ChatOptions
            {
                Temperature = 0.7f,
                ResponseFormat = ChatResponseFormat.Json,
                Reasoning = new ReasoningOptions { Effort = ReasoningEffort.High },
            },
            Ct);

        Assert.Equal("""{"tags":[]}""", response.Text);
        var request = JsonDocument.Parse(Assert.Single(_server.LogEntries).RequestMessage!.Body!).RootElement;
        Assert.Equal("local-model", request.GetProperty("model").GetString());
        Assert.False(request.TryGetProperty("temperature", out _));
        Assert.False(request.TryGetProperty("response_format", out _));
        Assert.False(request.TryGetProperty("reasoning_effort", out _));
    }

    [Fact]
    public async Task Supported_capabilities_are_sent_and_token_usage_is_preserved()
    {
        _server.Given(Request.Create().WithPath("/v1/chat/completions").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
                .WithBody("""
                    {"choices":[{"message":{"role":"assistant","content":"```json\n{\"ok\":true}\n```"},"finish_reason":"stop"}],"usage":{"prompt_tokens":12,"completion_tokens":7,"total_tokens":19}}
                    """));
        using var provider = Services(options =>
        {
            options.Url = _server.Url + "/v1/";
            options.Model = "local-model";
            options.KeyFile = "";
            options.Temperature = 0;
        });
        var monitor = provider.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<KennyOptions>>();
        using var client = new OpenAiCompatibleChatClient(
            new HttpClient(), new Kenny.Core.Ocr.MistralKey(monitor), monitor,
            NullLogger<OpenAiCompatibleChatClient>.Instance);

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            new ChatOptions { Temperature = 0, ResponseFormat = ChatResponseFormat.Json },
            Ct);

        Assert.Equal("""{"ok":true}""", response.Text);
        Assert.Equal(12, response.Usage?.InputTokenCount);
        Assert.Equal(7, response.Usage?.OutputTokenCount);
        var request = JsonDocument.Parse(Assert.Single(_server.LogEntries).RequestMessage!.Body!).RootElement;
        Assert.Equal(0, request.GetProperty("temperature").GetDouble());
        Assert.Equal("json_object", request.GetProperty("response_format").GetProperty("type").GetString());
        Assert.Equal("high", request.GetProperty("reasoning_effort").GetString());
    }

    [Fact]
    public async Task Missing_remote_key_returns_the_provider_no_key_failure()
    {
        using var provider = Services(options =>
        {
            options.Url = "https://openai.example/v1/";
            options.Model = "remote-model";
            options.KeyFile = "";
        });
        var monitor = provider.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<KennyOptions>>();
        using var client = new OpenAiCompatibleChatClient(
            new HttpClient(), new Kenny.Core.Ocr.MistralKey(monitor), monitor,
            NullLogger<OpenAiCompatibleChatClient>.Instance);

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Synthetic request")], cancellationToken: Ct);

        Assert.Equal(ChatFailure.NoKey, Assert.IsType<ChatAnswer>(response.RawRepresentation).Failure);
        Assert.Empty(_server.LogEntries);
    }

    [Fact]
    public async Task Http_failures_keep_the_status_for_analyzer_policy()
    {
        _server.Given(Request.Create().WithPath("/v1/chat/completions").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(401).WithHeader("Content-Type", "application/json")
                .WithBody("""{"error":{"message":"synthetic unauthorized"}}"""));
        using var provider = Services(options =>
        {
            options.Url = _server.Url + "/v1/";
            options.Model = "local-model";
            options.KeyFile = "";
        });
        var monitor = provider.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<KennyOptions>>();
        using var client = new OpenAiCompatibleChatClient(
            new HttpClient(), new Kenny.Core.Ocr.MistralKey(monitor), monitor,
            NullLogger<OpenAiCompatibleChatClient>.Instance);

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Synthetic request")], cancellationToken: Ct);

        var answer = Assert.IsType<ChatAnswer>(response.RawRepresentation);
        Assert.Equal(ChatFailure.Http, answer.Failure);
        Assert.Equal(401, answer.StatusCode);
    }

    static ServiceProvider Services(Action<AiOptions> configure)
    {
        var services = new ServiceCollection();
        services.AddOptions<KennyOptions>().Configure(options => configure(options.Ai));
        return services.BuildServiceProvider();
    }

    public void Dispose() => _server.Dispose();
}
