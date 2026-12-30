using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using Bunit;
using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Ocr;
using Kenny.Core.Settings;
using Kenny.Core.Transfer;
using Kenny.Web.Access;
using Kenny.Web.Components.Pages.Settings;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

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
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await chat.GetResponseAsync(messages, cancellationToken: Ct));
        Assert.Empty(await embeddings.GenerateAsync(["Synthetic text"], cancellationToken: Ct));
        await ocr.ReadAsync([1], Ct);
        Assert.Equal(3, requests.Count);

        // Reload the persisted settings, then re-enable without supplying the key again.
        await services.GetRequiredService<SettingsStore>().ReloadAfterResetAsync(Ct);
        Assert.Equal(AiProvider.None, await editor.ProviderAsync(admin, Ct));
        Assert.True((await editor.SaveAsync(admin, AiProvider.Mistral, null, Ct)).Saved);
        await chat.GetResponseAsync(messages, cancellationToken: Ct);
        Assert.Equal(("/v1/chat/completions", Key), requests.Last());
        Assert.True((await editor.SaveAsync(admin, AiProvider.Mistral, "synthetic-replacement", Ct)).Saved);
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
        Assert.True((await editor.SaveAsync(admin, null, null, Ct)).Saved);
        Assert.Equal(AiProvider.None, monitor.CurrentValue.Ai.Provider);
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

        Assert.Null(await editor.ProviderAsync(member, Ct));
        Assert.Equal([SettingsProblem.AiAdminRequired],
            (await editor.SaveAsync(member with { IsAdmin = true }, AiProvider.Mistral, Key, Ct)).Problems);
        Assert.Equal([SettingsProblem.AiKeyRequired], (await editor.SaveAsync(admin, AiProvider.Mistral, null, Ct)).Problems);
        Assert.Equal(AiProvider.None, await editor.ProviderAsync(admin, Ct));
        await File.WriteAllTextAsync(keyFile, Key, Ct);
        Assert.True((await editor.SaveAsync(admin, AiProvider.Mistral, null, Ct)).Saved);
        Assert.Equal(AiProvider.Mistral, await editor.ProviderAsync(admin, Ct));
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

        Assert.Equal([SettingsProblem.AiKeyEndpoint], (await editor.SaveAsync(admin, AiProvider.Mistral, Key, Ct)).Problems);
        Assert.Equal(AiProvider.None, await editor.ProviderAsync(admin, Ct));
    }

    static async Task<SignedInUser> AccountAsync(IServiceProvider services, bool admin)
    {
        var result = await services.GetRequiredService<AccountService>()
            .CreateAsync(admin ? "ai-admin" : "ai-member", null, "synthetic-password-1", admin, null, Ct);
        return Assert.IsType<SignedInUser>(result.Account);
    }

    sealed class RecordingHandler(ConcurrentQueue<(string Path, string? Key)> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Enqueue((request.RequestUri?.AbsolutePath ?? "", request.Headers.Authorization?.Parameter));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        }
    }
}
