using System.Collections.Concurrent;
using System.Globalization;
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
using Kenny.Web;
using Kenny.Web.Access;
using Kenny.Web.Components.Pages.Settings;
using Kenny.Web.Components.Settings;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace Kenny.Tests.Web;

[Trait("Area", "ui-copy")]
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

        using var browser = host.CreateClient();
        var overview = await browser.GetStringAsync(new Uri("/privacy-ai", UriKind.Relative), Ct);
        Assert.Contains("Privacy &amp; AI Center", overview, StringComparison.Ordinal);
        Assert.DoesNotContain("mistral-key", overview, StringComparison.Ordinal);
        Assert.Empty(requests);

        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized(admin.Username);
        context.Services.AddKennyLocalization();
        context.Services.AddScoped<AiProbeHistory>();
        context.Services.AddSingleton(editor);
        context.Services.AddSingleton(services.GetRequiredService<AiConnectionCheck>());
        context.Services.AddSingleton(monitor);
        var page = context.Render<AiSettingsPage>(parameters => parameters.AddCascadingValue(
            Task.FromResult(new AuthenticationState(KennyClaims.Principal(admin)))));

        Choose(page, AiProvider.Mistral);
        Assert.Equal("password", page.Find("#mistral-key").GetAttribute("type"));
        page.Find("#mistral-key").Change(Key);
        await page.Find("form").SubmitAsync();
        Assert.Empty(requests);
        Assert.Equal(AiProvider.None, monitor.CurrentValue.Ai.Provider);
        Assert.DoesNotContain(Key, page.Markup, StringComparison.Ordinal);
        page.Find("#ai-cancel").Click();
        Assert.Equal(AiProvider.None, monitor.CurrentValue.Ai.Provider);
        Choose(page, AiProvider.Mistral);
        page.Find("#mistral-key").Change(Key);
        await page.Find("form").SubmitAsync();
        await page.Find("#ai-apply").ClickAsync();
        page.WaitForAssertion(() => Assert.Contains("AI settings saved.", page.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain(Key, page.Markup, StringComparison.Ordinal);
        Assert.Equal(AiProvider.Mistral, monitor.CurrentValue.Ai.Provider);

        await chat.GetResponseAsync(messages, cancellationToken: Ct);
        await embeddings.GenerateAsync(["Synthetic text"], cancellationToken: Ct);
        var ocr = services.GetRequiredService<MistralOcrClient>();
        await ocr.ReadAsync([1], Ct);
        Assert.Equal([("/v1/chat/completions", Key), ("/v1/embeddings", Key), ("/v1/ocr", Key)], requests);

        Choose(page, AiProvider.None);
        await page.Find("#ai-apply").ClickAsync();
        Assert.Equal(AiProvider.None, monitor.CurrentValue.Ai.Provider);
        Assert.Equal("No AI connection: AI assistance is off", page.Find("#ai-connection-status").TextContent.Trim());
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
    [InlineData(HttpStatusCode.OK, false, false, false, "Connection check successful. The AI service replied.")]
    [InlineData(HttpStatusCode.Unauthorized, false, false, false, "The AI service denied access. Check the API key and whether your account can use this model.")]
    [InlineData(HttpStatusCode.NotFound, false, false, false, "The AI service could not find the model or requested address. Check the model ID and server address.")]
    [InlineData(HttpStatusCode.InternalServerError, false, false, false, "The test request failed. Check the provider settings and try again.")]
    [InlineData(HttpStatusCode.OK, false, true, false, "The AI service replied, but Kenny could not use the response. Check that the selected model supports chat.")]
    [InlineData(HttpStatusCode.OK, false, false, true, "Kenny could not reach the AI service or did not receive a reply in time. Check the connection and try again.")]
    [InlineData(HttpStatusCode.OK, true, false, false, "The estimated cost of this test would exceed your daily spending limit. No test was sent.")]
    public async Task Connection_status_checks_the_saved_key_with_a_single_synthetic_request(
        HttpStatusCode response, bool atLimit, bool invalidReply, bool unreachable, string status)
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
                    if (unreachable)
                        throw new HttpRequestException("Synthetic connection failure");
                    return new HttpResponseMessage(response)
                    {
                        Content = new StringContent(invalidReply ? "{}" : MistralMock.ChatAnswer("OK")),
                    };
                }))));
        var services = host.Services;
        var admin = await AccountAsync(services, true);
        var editor = services.GetRequiredService<AiSettings>();
        Assert.True((await editor.SaveAsync(admin, AiProvider.Mistral, Key, null, Ct)).Saved);

        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized(admin.Username);
        context.Services.AddKennyLocalization();
        context.Services.AddScoped<AiProbeHistory>();
        context.Services.AddSingleton(editor);
        context.Services.AddSingleton(services.GetRequiredService<AiConnectionCheck>());
        var monitor = services.GetRequiredService<IOptionsMonitor<KennyOptions>>();
        context.Services.AddSingleton(monitor);
        context.Services.AddSingleton(services.GetRequiredService<Spending>());
        var write = context.JSInterop.SetupVoid("sessionStorage.setItem", _ => true);
        write.SetVoidResult();
        var read = context.JSInterop.Setup<string?>("sessionStorage.getItem", _ => true);
        read.SetResult(null);
        var initialOverview = context.Render<PrivacyAiPage>();
        initialOverview.WaitForAssertion(() => Assert.Equal("Not checked", initialOverview.Find("#privacy-ai-last-check").TextContent.Trim()));
        var page = context.Render<AiSettingsPage>(parameters => parameters.AddCascadingValue(
            Task.FromResult(new AuthenticationState(KennyClaims.Principal(admin)))));

        page.WaitForElement("#ai-check-connection", TimeSpan.FromSeconds(15));
        Assert.Equal("Mistral connection: Not checked", page.Find("#ai-connection-status").TextContent.Trim());
        Assert.Empty(requests);
        await page.Find("#ai-check-connection").ClickAsync();

        Assert.Equal($"Mistral connection: {status}", page.Find("#ai-connection-status").TextContent.Trim());
        var stored = Assert.IsType<string>(Assert.Single(write.Invocations).Arguments[1]);
        Assert.DoesNotContain(Key, stored, StringComparison.Ordinal);
        read.SetResult(stored);
        var testedOverview = context.Render<PrivacyAiPage>();
        testedOverview.WaitForAssertion(() => Assert.Equal(status, testedOverview.Find("#privacy-ai-last-check").TextContent.Trim()));
        testedOverview.WaitForElement("#usage-title");
        Assert.Equal(atLimit, testedOverview.Markup.Contains("Today's spending limit has been reached", StringComparison.Ordinal));
        Assert.DoesNotContain(Key, page.Markup, StringComparison.Ordinal);
        await page.Find($"input[name='ai-provider'][value='{AiProvider.Local}']").ChangeAsync(AiProvider.Local);
        page.WaitForAssertion(() => Assert.True(page.Find("#ai-check-connection").HasAttribute("disabled")));
        await services.GetRequiredService<SettingsStore>().ReloadAfterResetAsync(Ct);
        testedOverview.WaitForAssertion(() => Assert.Contains("Settings have changed since the last check", testedOverview.Find("#privacy-ai-last-check").TextContent, StringComparison.Ordinal));
        Assert.Equal(2, read.Invocations.Count);
        var staleOverview = context.Render<PrivacyAiPage>();
        staleOverview.WaitForAssertion(() => Assert.Contains("Settings have changed since the last check", staleOverview.Find("#privacy-ai-last-check").TextContent, StringComparison.Ordinal));
        if (atLimit)
            Assert.Empty(requests);
        else
            Assert.Equal(("/v1/chat/completions", Key), Assert.Single(requests));
    }

    [Fact]
    public async Task Connection_check_reports_disabled_missing_key_stale_settings_and_missing_admin_without_requests()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>
        {
            ["Kenny:Ai:Provider"] = AiProvider.Mistral,
            ["Kenny:Ai:KeyFile"] = "",
        });
        var requests = new ConcurrentQueue<(string Path, string? Key)>();
        await using var host = app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddHttpClient<MistralChatClient>().ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(requests))));
        var services = host.Services;
        var admin = await AccountAsync(services, true);
        var member = await AccountAsync(services, false);
        var settings = services.GetRequiredService<AiSettings>();
        var check = services.GetRequiredService<AiConnectionCheck>();
        var initial = Assert.IsType<AiSettingsState>(await settings.ReadAsync(admin, Ct));

        Assert.Equal(AiConnectionStatus.AdminRequired, await check.CheckAsync(member, initial, Ct));
        Assert.Equal(AiConnectionStatus.NoKey, await check.CheckAsync(admin, initial, Ct));
        Assert.True((await settings.SaveAsync(admin, AiProvider.None, null, null, Ct)).Saved);
        Assert.Equal(AiConnectionStatus.SettingsChanged, await check.CheckAsync(admin, initial, Ct));
        var disabled = Assert.IsType<AiSettingsState>(await settings.ReadAsync(admin, Ct));
        Assert.Equal(AiConnectionStatus.Disabled, await check.CheckAsync(admin, disabled, Ct));
        Assert.Empty(requests);
    }

    [Fact]
    public void Data_flow_disclosure_distinguishes_first_hops_and_hidden_inactive_destinations()
    {
        const string customHost = "synthetic-operator.invalid";
        var options = new KennyOptions();
        options.Ai.Provider = AiProvider.Mistral;
        options.Ocr.Provider = OcrEngine.Compare;
        options.Ocr.Url = $"https://{customHost}/";
        using var context = new BunitContext();
        context.Services.AddKennyLocalization();

        var remote = context.Render<PrivacyAiDisclosure>(p => p.Add(c => c.State, AiCapabilities.From(options)));

        Assert.Contains("not verified", remote.Markup, StringComparison.Ordinal);
        Assert.Contains("Mistral", remote.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain(customHost, remote.Markup, StringComparison.Ordinal);

        options.Ai.Provider = AiProvider.None;
        var disabled = context.Render<PrivacyAiDisclosure>(p => p.Add(c => c.State, AiCapabilities.From(options)));

        Assert.Contains("External text recognition is configured but switched off", disabled.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("not verified", disabled.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Mistral", disabled.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Data_flow_map_marks_external_unverified_and_inactive_paths()
    {
        var options = new KennyOptions();
        options.Ai.Provider = AiProvider.Mistral;
        options.Ocr.Provider = OcrEngine.Compare;
        options.Ocr.Url = "https://synthetic-operator.invalid/";
        using var context = new BunitContext();
        context.Services.AddKennyLocalization();

        var remote = context.Render<DataFlowMap>(p => p.Add(c => c.State, AiCapabilities.From(options)));

        Assert.Contains("Suggestions for document details and tags", remote.Find(".flow-zone-external").TextContent, StringComparison.Ordinal);
        Assert.Contains("Text recognition", remote.Find(".flow-zone-unverified").TextContent, StringComparison.Ordinal);
        Assert.Contains("No feature shown here uses this service.", remote.Find(".flow-zone-self").TextContent, StringComparison.Ordinal);

        options.Ai.Provider = AiProvider.None;
        var disabled = context.Render<DataFlowMap>(p => p.Add(c => c.State, AiCapabilities.From(options)));

        Assert.Empty(disabled.FindAll(".flow-zone-unverified"));
        Assert.Contains("No feature shown here uses this service.", disabled.Find(".flow-zone-external").TextContent, StringComparison.Ordinal);
        Assert.Contains("Text recognition", disabled.Find(".flow-zone:not(.flow-zone-self):not(.flow-zone-external)").TextContent,
            StringComparison.Ordinal);
        Assert.Contains("Off in this mode: Suggestions for document details and tags", disabled.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Guided_setup_welcomes_with_the_comic_previews_choices_without_saving_and_needs_explicit_confirmation()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>
        {
            ["Kenny:Ai:Provider"] = AiProvider.Mistral,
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
        var admin = await AccountAsync(services, true);
        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized(admin.Username).SetRoles(KennyClaims.AdminRole);
        context.Services.AddKennyLocalization();
        context.Services.AddScoped<AiProbeHistory>();
        context.Services.AddSingleton(editor);
        context.Services.AddSingleton(services.GetRequiredService<AiConnectionCheck>());
        context.Services.AddSingleton(monitor);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("privacy-ai/setup");

        var page = context.Render<AiSettingsPage>(parameters => parameters.AddCascadingValue(
            Task.FromResult(new AuthenticationState(KennyClaims.Principal(admin)))));

        page.WaitForElement("#ai-welcome-start", TimeSpan.FromSeconds(15));
        Assert.Contains("kenny-first-run-en.webp", page.Find("img.comic-strip").GetAttribute("src"), StringComparison.Ordinal);
        Assert.Contains("So… this is your paperwork?", page.Find("details").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("input[name='ai-provider']"));
        page.Find("#ai-welcome-start").Click();

        Assert.Empty(page.FindAll($"input[value='{ProviderMark.Lumo}']"));
        Assert.Equal("true", page.Find($"[data-provider='{ProviderMark.Lumo}']").GetAttribute("data-planned"));
        Choose(page, AiProvider.None);
        Assert.True(page.Find("#ai-apply").HasAttribute("disabled"));
        Assert.False(editor.HasSavedChoice);
        page.Find("#ai-confirm").Change(true);
        await page.Find("#ai-apply").ClickAsync();

        page.WaitForAssertion(() => Assert.Contains("AI settings saved.", page.Markup, StringComparison.Ordinal));
        Assert.Equal(AiProvider.None, monitor.CurrentValue.Ai.Provider);
        Assert.True(editor.HasSavedChoice);
        Assert.Empty(requests);
    }

    [Fact]
    public void Welcome_comic_uses_the_German_strip_and_transcript_for_German_users()
    {
        using var context = new BunitContext();
        context.Services.AddLocalization(options => options.ResourcesPath = "Resources");
        context.Services.AddKennyLocalization();
        context.Services.AddSingleton<IStringLocalizer<Messages>, StringLocalizer<Messages>>();
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(UiLanguage.German);

            var comic = context.Render<FirstRunComic>();

            Assert.Contains("kenny-first-run-de.webp", comic.Find("img.comic-strip").GetAttribute("src"), StringComparison.Ordinal);
            Assert.Contains("kenny-first-run-de.webp", comic.Find("[role='img']").GetAttribute("style"), StringComparison.Ordinal);
            Assert.Contains("Na… ist das dein Papierkram?", comic.Find("details").TextContent, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task Picking_a_provider_card_explains_it_without_saving_or_contacting_the_provider()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>
        {
            ["Kenny:Ai:Provider"] = AiProvider.None,
            ["Kenny:Ai:KeyFile"] = "",
        });
        var requests = new ConcurrentQueue<(string Path, string? Key)>();
        await using var host = app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddHttpClient<MistralChatClient>().ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(requests))));
        var services = host.Services;
        var editor = services.GetRequiredService<AiSettings>();
        var monitor = services.GetRequiredService<IOptionsMonitor<KennyOptions>>();
        var admin = await AccountAsync(services, true);
        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized(admin.Username);
        context.Services.AddKennyLocalization();
        context.Services.AddScoped<AiProbeHistory>();
        context.Services.AddSingleton(editor);
        context.Services.AddSingleton(services.GetRequiredService<AiConnectionCheck>());
        context.Services.AddSingleton(monitor);
        var page = context.Render<AiSettingsPage>(parameters => parameters.AddCascadingValue(
            Task.FromResult(new AuthenticationState(KennyClaims.Principal(admin)))));

        page.WaitForElement($"input[name='ai-provider'][value='{AiProvider.Mistral}']", TimeSpan.FromSeconds(15)).Change(AiProvider.Mistral);

        page.WaitForAssertion(() => Assert.Contains("A Mistral API key that lets Kenny use your Mistral account.", page.Find("[aria-labelledby='provider-detail-title']").TextContent,
            StringComparison.Ordinal));
        Assert.Contains("Suggestions for document details and tags", page.Find(".flow-zone-external").TextContent, StringComparison.Ordinal);
        Assert.Equal(AiProvider.None, monitor.CurrentValue.Ai.Provider);
        Assert.False(editor.HasSavedChoice);
        Assert.Empty(requests);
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
        context.Services.AddScoped<AiProbeHistory>();
        context.Services.AddSingleton(editor);
        context.Services.AddSingleton(services.GetRequiredService<AiConnectionCheck>());
        context.Services.AddSingleton(services.GetRequiredService<IOptionsMonitor<KennyOptions>>());
        var page = context.Render<AiSettingsPage>(parameters => parameters.AddCascadingValue(
            Task.FromResult(new AuthenticationState(KennyClaims.Principal(admin)))));
        Choose(page, AiProvider.Local);
        page.Find("#local-ai-endpoint").Change(endpoint.AbsoluteUri);
        page.Find("#local-ai-model").Change("synthetic-local-model");
        await page.Find("form").SubmitAsync();
        await page.Find("#ai-apply").ClickAsync();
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

    [Fact]
    public async Task Confirmation_rejects_stale_options_and_deployment_reset_that_would_resume_remote_ocr()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>
        {
            ["Kenny:Ai:Provider"] = AiProvider.Mistral,
            ["Kenny:Ocr:Provider"] = OcrEngine.Compare,
            ["Kenny:Ocr:TestDocumentsOnly"] = "true",
        });
        var services = app.Services;
        var editor = services.GetRequiredService<AiSettings>();
        var admin = await AccountAsync(services, true);
        var options = services.GetRequiredService<IOptionsMonitor<KennyOptions>>();
        var original = options.CurrentValue;

        Assert.True((await editor.ConfirmAsync(admin, AiProvider.None, null, null, original, Ct)).Saved);
        Assert.Equal([SettingsProblem.AiSettingsChanged],
            (await editor.ConfirmAsync(admin, null, null, null, original, Ct)).Problems);
        Assert.Equal([SettingsProblem.AiWouldEnableRemoteOcr],
            (await editor.ConfirmAsync(admin, null, null, null, options.CurrentValue, Ct)).Problems);
        Assert.Equal([SettingsProblem.AiWouldEnableRemoteOcr],
            (await editor.ConfirmAsync(admin, AiProvider.Mistral, Key, null, options.CurrentValue, Ct)).Problems);
        Assert.Equal(AiProvider.None, options.CurrentValue.Ai.Provider);
    }

    static void Choose(IRenderedComponent<AiSettingsPage> page, string provider)
    {
        page.WaitForElement($"input[name='ai-provider'][value='{provider}']", TimeSpan.FromSeconds(15)).Change(provider);
        page.WaitForElement($".decision-card-selected[data-provider='{provider}']");
        page.Find("#ai-understand").Click();
        page.Find("#ai-configure").Click();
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
