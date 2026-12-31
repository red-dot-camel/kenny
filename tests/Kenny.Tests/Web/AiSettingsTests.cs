using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using Bunit;
using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Ocr;
using Kenny.Core.Settings;
using Kenny.Core.Transfer;
using Kenny.Tests.Ocr;
using Kenny.Web.Access;
using Kenny.Web.Components.Pages.Settings;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace Kenny.Tests.Web;

public sealed class AiSettingsTests
{
    const string Key = "synthetic-mistral-key";
    static CancellationToken Ct => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task Saving_the_form_switches_live_providers_and_keeps_the_key_write_only()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>
        {
            ["Kenny:Ai:Provider"] = AiProvider.None,
            ["Kenny:Ai:KeyFile"] = "",
        });
        var requests = new ConcurrentQueue<(string Path, string? Key)>();
        await using var host = app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient<MistralChatClient>().ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(requests));
            services.AddHttpClient<MistralEmbeddingGenerator>().ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(requests));
            services.AddHttpClient<MistralOcrClient>().ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(requests));
        }));
        var services = host.Services;
        var editor = services.GetRequiredService<AiSettings>();
        var monitor = services.GetRequiredService<IOptionsMonitor<KennyOptions>>();
        var chat = services.GetRequiredService<IChatClient>();
        var embeddings = services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();
        var admin = await AccountAsync(services, true);
        var messages = new[] { new ChatMessage(ChatRole.User, "Synthetic question") };
        Assert.Equal(AiProvider.None, chat.GetService<ChatClientMetadata>()?.ProviderName);

        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized(admin.Username);
        context.Services.AddKennyLocalization();
        context.Services.AddSingleton(editor);
        context.Services.AddSingleton(services.GetRequiredService<AiConnectionCheck>());
        context.Services.AddSingleton(monitor);
        var page = context.Render<AiSettingsPage>(parameters => parameters.AddCascadingValue(
            Task.FromResult(new AuthenticationState(KennyClaims.Principal(admin)))));

        page.WaitForElement("#ai-provider", TimeSpan.FromSeconds(15)).Change(AiProvider.Mistral);
        Assert.Equal("password", page.Find("#mistral-key").GetAttribute("type"));
        page.Find("#mistral-key").Change(Key);
        await page.Find("form").SubmitAsync();
        page.WaitForAssertion(() => Assert.Contains("AI settings saved.", page.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain(Key, page.Markup, StringComparison.Ordinal);
        Assert.Equal(AiProvider.Mistral, monitor.CurrentValue.Ai.Provider);

        await chat.GetResponseAsync(messages, cancellationToken: Ct);
        await embeddings.GenerateAsync(["Synthetic text"], cancellationToken: Ct);
        var ocr = services.GetRequiredService<MistralOcrClient>();
        await ocr.ReadAsync([1], Ct);
        Assert.Equal([("/v1/chat/completions", Key), ("/v1/embeddings", Key), ("/v1/ocr", Key)], requests);

        page.Find("#ai-provider").Change(AiProvider.None);
        await page.Find("form").SubmitAsync();
        Assert.Equal(AiProvider.None, monitor.CurrentValue.Ai.Provider);
        Assert.Equal("No AI connection: Disabled", page.Find("#ai-connection-status").TextContent.Trim());
        Assert.Empty(page.FindAll("#ai-check-connection"));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await chat.GetResponseAsync(messages, cancellationToken: Ct));
        Assert.Empty(await embeddings.GenerateAsync(["Synthetic text"], cancellationToken: Ct));
        await ocr.ReadAsync([1], Ct);
        Assert.Equal(3, requests.Count);

        // Reload the persisted settings, then re-enable without supplying the key again.
        await services.GetRequiredService<SettingsStore>().ReloadAfterResetAsync(Ct);
        Assert.Equal(AiProvider.None, (await editor.ReadAsync(admin, Ct))?.Provider);
        Assert.True((await editor.SaveAsync(admin, AiProvider.Mistral, null, null, Ct)).Saved);
        await chat.GetResponseAsync(messages, cancellationToken: Ct);
        Assert.Equal(("/v1/chat/completions", Key), requests.Last());
        Assert.True((await editor.SaveAsync(admin, AiProvider.Mistral, "synthetic-replacement", null, Ct)).Saved);
        await chat.GetResponseAsync(messages, cancellationToken: Ct);
        Assert.Equal(("/v1/chat/completions", "synthetic-replacement"), requests.Last());

        await using var db = await services.GetRequiredService<IDbContextFactory<KennyDb>>().CreateDbContextAsync(Ct);
        var row = await db.Settings.SingleAsync(setting => setting.Key == "ai", Ct);
        Assert.DoesNotContain("synthetic-", row.Json, StringComparison.Ordinal);
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "test.zip");
        await services.GetRequiredService<InstanceExporter>().ExportAsync(path, Guid.NewGuid(), DateTimeOffset.UtcNow, _ => { }, Ct);
        using var archive = ZipFile.OpenRead(path);
        await using var settings = Assert.Single(archive.Entries, entry => entry.FullName == "data/settings.ndjson").Open();
        using var reader = new StreamReader(settings);
        var exported = await reader.ReadToEndAsync(Ct);
        Assert.DoesNotContain("ProtectedKey", exported, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("synthetic-", exported, StringComparison.Ordinal);
        Assert.True((await editor.SaveAsync(admin, null, null, null, Ct)).Saved);
        Assert.Equal(AiProvider.None, monitor.CurrentValue.Ai.Provider);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, false, "Connected. The chat model replied.")]
    [InlineData(HttpStatusCode.Unauthorized, false, "The provider rejected the key or denied access.")]
    [InlineData(HttpStatusCode.OK, true, "The request would exceed the daily AI spending limit.")]
    public async Task Connection_status_checks_the_saved_key_with_a_single_synthetic_request(
        HttpStatusCode response, bool atLimit, string status)
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>
        {
            ["Kenny:Ai:Provider"] = AiProvider.None,
            ["Kenny:Ai:KeyFile"] = "",
            ["Kenny:Ai:DailyLimitUsd"] = atLimit ? "0" : "2",
        });
        var requests = new ConcurrentQueue<(string Path, string? Key)>();
        await using var host = app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddHttpClient<MistralChatClient>().ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(
                requests, async (request, cancellationToken) =>
                {
                    var content = Assert.IsAssignableFrom<HttpContent>(request.Content);
                    using var body = JsonDocument.Parse(await content.ReadAsStringAsync(cancellationToken));
                    var message = Assert.Single(body.RootElement.GetProperty("messages").EnumerateArray());
                    Assert.Equal("Reply with OK only.", message.GetProperty("content").GetString());
                    return new HttpResponseMessage(response) { Content = new StringContent(MistralMock.ChatAnswer("OK")) };
                }))));
        var services = host.Services;
        var admin = await AccountAsync(services, true);
        var editor = services.GetRequiredService<AiSettings>();
        Assert.True((await editor.SaveAsync(admin, AiProvider.Mistral, Key, null, Ct)).Saved);

        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized(admin.Username);
        context.Services.AddKennyLocalization();
        context.Services.AddSingleton(editor);
        context.Services.AddSingleton(services.GetRequiredService<AiConnectionCheck>());
        var page = context.Render<AiSettingsPage>(parameters => parameters.AddCascadingValue(
            Task.FromResult(new AuthenticationState(KennyClaims.Principal(admin)))));

        page.WaitForElement("#ai-check-connection", TimeSpan.FromSeconds(15));
        Assert.Equal("Mistral connection: Not checked", page.Find("#ai-connection-status").TextContent.Trim());
        Assert.Empty(requests);
        await page.Find("#ai-check-connection").ClickAsync();

        Assert.Equal($"Mistral connection: {status}", page.Find("#ai-connection-status").TextContent.Trim());
        if (atLimit)
            Assert.Empty(requests);
        else
            Assert.Equal(("/v1/chat/completions", Key), Assert.Single(requests));
        Assert.DoesNotContain(Key, page.Markup, StringComparison.Ordinal);
        page.Find("#mistral-key").Change("unsaved-test-key");
        Assert.True(page.Find("#ai-check-connection").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Only_a_current_admin_can_change_the_mode_and_a_configured_key_file_still_works()
    {
        using var folder = new TempFolder();
        var keyFile = Path.Combine(folder.Path, "test-key");
        await using var app = new KennyWebFactory(new Dictionary<string, string?>
        {
            ["Kenny:Ai:Provider"] = AiProvider.None,
            ["Kenny:Ai:KeyFile"] = keyFile,
        });
        var services = app.Services;
        var editor = services.GetRequiredService<AiSettings>();
        var admin = await AccountAsync(services, true);
        var member = await AccountAsync(services, false);

        Assert.Null(await editor.ReadAsync(member, Ct));
        Assert.Equal([SettingsProblem.AiAdminRequired],
            (await editor.SaveAsync(member with { IsAdmin = true }, AiProvider.Mistral, Key, null, Ct)).Problems);
        Assert.Equal([SettingsProblem.AiKeyRequired], (await editor.SaveAsync(admin, AiProvider.Mistral, null, null, Ct)).Problems);
        Assert.Equal(AiProvider.None, (await editor.ReadAsync(admin, Ct))?.Provider);
        await File.WriteAllTextAsync(keyFile, Key, Ct);
        Assert.True((await editor.SaveAsync(admin, AiProvider.Mistral, null, null, Ct)).Saved);
        Assert.Equal(AiProvider.Mistral, (await editor.ReadAsync(admin, Ct))?.Provider);
    }

    [Fact]
    public async Task A_ui_key_cannot_be_saved_for_a_custom_endpoint()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>
        {
            ["Kenny:Ai:Provider"] = AiProvider.None,
            ["Kenny:Ai:Url"] = "https://api.mistral.ai.example.test/",
        });
        var services = app.Services;
        var editor = services.GetRequiredService<AiSettings>();
        var admin = await AccountAsync(services, true);

        Assert.Equal([SettingsProblem.AiKeyEndpoint], (await editor.SaveAsync(admin, AiProvider.Mistral, Key, null, Ct)).Problems);
        Assert.Equal(AiProvider.None, (await editor.ReadAsync(admin, Ct))?.Provider);
    }

    [Fact]
    public async Task Local_mode_uses_the_saved_model_without_a_cloud_key_embeddings_or_redirects()
    {
        using var server = WireMockServer.Start();
        var endpoint = new UriBuilder(Assert.IsType<string>(server.Url)) { Host = "127.0.0.1", Path = "/v1" }.Uri;
        server.Given(Request.Create().WithPath("/v1/chat/completions").UsingPost().WithHeader("Authorization", "Bearer local"))
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json")
                .WithBody("""{"choices":[{"message":{"role":"assistant","content":"{\"tags\":[]}"},"finish_reason":"stop"}],"usage":{"prompt_tokens":12,"completion_tokens":7,"total_tokens":19}}"""));
        using var folder = new TempFolder();
        var keyFile = Path.Combine(folder.Path, "test-key");
        await File.WriteAllTextAsync(keyFile, Key, Ct);
        await using var app = new KennyWebFactory(new Dictionary<string, string?> { ["Kenny:Ai:KeyFile"] = keyFile });
        var cloud = new ConcurrentQueue<(string Path, string? Key)>();
        await using var host = app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient<MistralChatClient>().ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(cloud));
            services.AddHttpClient<MistralEmbeddingGenerator>().ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(cloud));
        }));
        var services = host.Services;
        var editor = services.GetRequiredService<AiSettings>();
        var admin = await AccountAsync(services, true);
        var tasks = services.GetRequiredService<AiTaskChat>();
        var embeddings = services.GetRequiredService<AiTaskEmbeddings>();
        var deploymentMetadata = services.GetRequiredService<IChatClient>().GetService<ChatClientMetadata>();
        Assert.Equal(AiProvider.Mistral, deploymentMetadata?.ProviderName);

        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized(admin.Username);
        context.Services.AddKennyLocalization();
        context.Services.AddSingleton(editor);
        context.Services.AddSingleton(services.GetRequiredService<AiConnectionCheck>());
        context.Services.AddSingleton(services.GetRequiredService<IOptionsMonitor<KennyOptions>>());
        var page = context.Render<AiSettingsPage>(parameters => parameters.AddCascadingValue(
            Task.FromResult(new AuthenticationState(KennyClaims.Principal(admin)))));
        page.WaitForElement("#ai-provider", TimeSpan.FromSeconds(15)).Change(AiProvider.Local);
        page.WaitForElement("#local-ai-endpoint", TimeSpan.FromSeconds(15)).Change(endpoint.AbsoluteUri);
        page.Find("#local-ai-model").Change("synthetic-local-model");
        await page.Find("form").SubmitAsync();
        page.WaitForAssertion(() => Assert.Contains("AI settings saved.", page.Markup, StringComparison.Ordinal));
        await services.GetRequiredService<SettingsStore>().ReloadAfterResetAsync(Ct);
        Assert.Equal("synthetic-local-model", (await editor.ReadAsync(admin, Ct))?.Local.Model);

        var source = AiTaskSource.ForSource("test", "synthetic", 1);
        Assert.False(embeddings.Enabled);
        Assert.Empty((await embeddings.GenerateAsync(["Synthetic text"], source, Ct)).Vectors);
        var task = await tasks.StartAsync(new AiTaskDefinition("test", source, 1, "v1"), Ct);
        var messages = new[] { new ChatMessage(ChatRole.User, "Synthetic question") };
        var chatOptions = new ChatOptions { ModelId = "cloud-model", ResponseFormat = ChatResponseFormat.Json };
        var reply = await tasks.SendAsync(task, messages, chatOptions, Ct);
        Assert.Equal("""{"tags":[]}""", reply.Response.Text);
        Assert.Equal(0m, reply.CostUsd);
        using var request = JsonDocument.Parse(Assert.Single(server.LogEntries).RequestMessage?.Body ?? "");
        Assert.Equal("synthetic-local-model", request.RootElement.GetProperty("model").GetString());
        Assert.False(request.RootElement.TryGetProperty("response_format", out _));
        Assert.Empty(cloud);

        server.Reset();
        server.Given(Request.Create().WithPath("/v1/chat/completions").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(307).WithHeader("Location", new Uri(endpoint, "/redirected").AbsoluteUri));
        var redirected = await tasks.SendAsync(task, messages, chatOptions, Ct);
        Assert.Equal(307, redirected.ProviderAnswer?.StatusCode);
        Assert.Single(server.LogEntries);

        Assert.True((await editor.SaveAsync(admin, null, null, null, Ct)).Saved);
        var retry = await tasks.SendAsync(task, messages, chatOptions, Ct);
        Assert.Equal(ChatFailure.Unreachable, retry.ProviderAnswer?.Failure);
        Assert.Empty(cloud);
        Assert.True(embeddings.Enabled);
        await services.GetRequiredService<IChatClient>().GetResponseAsync(messages, cancellationToken: Ct);
        Assert.Equal(("/v1/chat/completions", Key), Assert.Single(cloud));
    }

    [Fact]
    public async Task Switching_to_local_mode_keeps_the_cost_of_an_in_flight_mistral_request()
    {
        using var folder = new TempFolder();
        var keyFile = Path.Combine(folder.Path, "test-key");
        await File.WriteAllTextAsync(keyFile, Key, Ct);
        await using var app = new KennyWebFactory(new Dictionary<string, string?> { ["Kenny:Ai:KeyFile"] = keyFile });
        var requests = new ConcurrentQueue<(string Path, string? Key)>();
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddHttpClient<MistralChatClient>().ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(
                requests, async (_, cancellationToken) =>
                {
                    received.SetResult();
                    await release.Task.WaitAsync(cancellationToken);
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(MistralMock.ChatAnswer("Synthetic answer")),
                    };
                }))));
        var services = host.Services;
        var editor = services.GetRequiredService<AiSettings>();
        var admin = await AccountAsync(services, true);
        var tasks = services.GetRequiredService<AiTaskChat>();
        var source = AiTaskSource.ForSource("test", "synthetic", 1);
        var task = await tasks.StartAsync(new AiTaskDefinition("test", source, 1, "v1"), Ct);
        var pending = tasks.SendAsync(task, [new ChatMessage(ChatRole.User, "Synthetic question")],
            new ChatOptions { MaxOutputTokens = 1000 }, Ct);
        try
        {
            await received.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            Assert.True((await editor.SaveAsync(admin, AiProvider.Local, null, new LocalAiOptions { Model = "local-model" }, Ct)).Saved);
        }
        finally
        {
            release.TrySetResult();
        }

        var reply = await pending;

        Assert.Equal(0.00175m, reply.CostUsd);
        Assert.Equal(0.00175m, (await services.GetRequiredService<Spending>().SummaryAsync(Ct)).TodayUsd);
        Assert.Equal(("/v1/chat/completions", Key), Assert.Single(requests));
    }

    static async Task<SignedInUser> AccountAsync(IServiceProvider services, bool admin)
    {
        var result = await services.GetRequiredService<AccountService>()
            .CreateAsync(admin ? "ai-admin" : "ai-member", null, "synthetic-password-1", admin, null, Ct);
        return Assert.IsType<SignedInUser>(result.Account);
    }

    sealed class RecordingHandler(
        ConcurrentQueue<(string Path, string? Key)> requests,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? respond = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Enqueue((request.RequestUri?.AbsolutePath ?? "", request.Headers.Authorization?.Parameter));
            return respond?.Invoke(request, cancellationToken) ?? Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        }
    }
}
