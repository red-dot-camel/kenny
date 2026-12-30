using System.Net;
using AngleSharp.Html.Parser;
using Bunit;
using Kenny.Core.Access;
using Kenny.Core.Archive;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Research;
using Kenny.Web;
using Kenny.Web.Access;
using Kenny.Web.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kenny.Tests.Web;

public sealed class AskKennyTests
{
    static readonly Dictionary<string, string?> Settings = new()
    {
        ["Kenny:Paperless:Url"] = "http://paperless-dev-webserver-1:8000",
        ["Kenny:Ocr:TestDocumentsOnly"] = "true",
    };
    static CancellationToken Ct => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task Home_is_the_default_page_and_links_to_Ask_in_the_main_navigation()
    {
        await using var app = new KennyWebFactory(Settings);
        using var client = app.CreateClient();
        var parser = new HtmlParser();

        var root = await parser.ParseDocumentAsync(await client.GetStringAsync(new Uri("/", UriKind.Relative), Ct), Ct);
        var ask = await client.GetStringAsync(new Uri("/ask", UriKind.Relative), Ct);

        Assert.Equal("How can Kenny help?", Assert.Single(root.QuerySelectorAll("main h1")).TextContent);
        Assert.Single(root.QuerySelectorAll("main section[aria-labelledby='scan-paper']"));
        Assert.Single(root.QuerySelectorAll("main input[type='file'][name='pdfs']"));
        Assert.Single(root.QuerySelectorAll("main a[href='research']"));
        Assert.Single(root.QuerySelectorAll("header nav a[href=''][aria-current='page']"));
        var askLink = Assert.Single(root.QuerySelectorAll("header nav a[href='ask']"));
        Assert.Equal("Ask Kenny", askLink.GetAttribute("aria-label"));
        Assert.Null(askLink.GetAttribute("aria-current"));

        var askPage = await parser.ParseDocumentAsync(ask, Ct);
        Assert.Single(askPage.QuerySelectorAll("header nav a[href='ask'][aria-current='page']"));
        Assert.Contains("Ask anything about your archive", ask, StringComparison.Ordinal);
        Assert.Contains("Search instead", ask, StringComparison.Ordinal);
        Assert.Contains("This conversation lives only in this tab.", ask, StringComparison.Ordinal);
        Assert.DoesNotContain("selected documents", ask, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Ask_falls_back_to_the_capture_home_when_AI_is_disabled()
    {
        var settings = new Dictionary<string, string?>(Settings) { ["Kenny:Ai:Provider"] = "None" };
        await using var app = new KennyWebFactory(settings);
        using var client = app.CreateClient();

        var home = await client.GetStringAsync(new Uri("/ask", UriKind.Relative), Ct);

        Assert.Contains("How can Kenny help?", home, StringComparison.Ordinal);
        Assert.Contains("Choose PDFs", home, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"ask\"", home, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ask_explains_when_indexing_is_stopped_by_the_daily_limit()
    {
        var settings = new Dictionary<string, string?>(Settings) { ["Kenny:Ai:DailyLimitUsd"] = "0" };
        await using var app = new KennyWebFactory(settings);
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await AddVisibleDocumentAsync(databases);
        using var client = app.CreateClient();
        var warmer = app.Services.GetServices<IHostedService>().OfType<DocumentEmbeddingWarmer>().Single();
        await warmer.SweepAsync(Ct);
        Assert.Equal(
            DocumentEmbeddingIndexState.DailyLimit,
            (await app.Services.GetRequiredService<DocumentEmbeddingIndexStatus>().GetAsync(Ct)).State);

        var page = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/ask", UriKind.Relative), Ct));

        Assert.Contains("today's AI spending limit is reached", page, StringComparison.Ordinal);
        Assert.Contains("Classic archive search still works", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Preparing search passages", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Research_and_Ask_pages_keep_the_same_filter_and_selection_scope()
    {
        await using var app = new KennyWebFactory(Settings);
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        var documentId = await AddVisibleDocumentAsync(databases);
        var workspace = app.Services.GetRequiredService<ResearchWorkspaceService>();
        var caller = new SignedInUser(42, TestUser.Username, "Test User", true, "test");
        await workspace.SaveAsync(new ResearchWorkspaceState
        {
            Filters = new DocumentSearchRequest { Text = "receipt", Limit = 25 },
            SelectedIds = [documentId],
        }, caller, Ct);
        using var client = app.CreateClient();

        var research = await client.GetStringAsync(new Uri("/research", UriKind.Relative), Ct);
        var ask = await client.GetStringAsync(new Uri("/research/ask", UriKind.Relative), Ct);

        Assert.Contains("Synthetic receipt", research, StringComparison.Ordinal);
        Assert.Contains("href=\"research/ask\"", research, StringComparison.Ordinal);
        Assert.Contains("1 selected documents", ask, StringComparison.Ordinal);
        Assert.Contains("Follow-up questions keep this same scope", ask, StringComparison.Ordinal);
        Assert.Contains("Back to results", ask, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/ask", "Preparing search passages: 0 of 1 documents indexed.")]
    [InlineData("/research/ask", "1 selected documents")]
    public async Task Ask_keeps_the_prerendered_form_and_context_when_it_becomes_interactive(string path, string notice)
    {
        var scoped = path == "/research/ask";
        await using var app = new KennyWebFactory(Settings);
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        var documentId = await AddVisibleDocumentAsync(databases);
        var caller = new SignedInUser(42, TestUser.Username, "Test User", true, "test");
        await app.Services.GetRequiredService<ResearchWorkspaceService>().SaveAsync(new()
        {
            Filters = new() { Text = "receipt" },
            SelectedIds = [documentId],
        }, caller, Ct);

        var authentication = Task.FromResult(new AuthenticationState(KennyClaims.Principal(caller)));
        var store = new StateStore();
        await using (var prerendering = AskContext(app, path, interactive: false))
        {
            var prerendered = prerendering.Render<AskKennyPage>(p => p.AddCascadingValue(authentication));
            prerendered.WaitForAssertion(() => Assert.Contains(notice, prerendered.Markup, StringComparison.Ordinal));
            await prerendering.Services.GetRequiredService<ComponentStatePersistenceManager>()
                .PersistStateAsync(store, prerendering.Renderer);
        }

        // The archive changes before the circuit starts. Scoped Ask must recheck visibility before answering.
        await using (var db = await databases.CreateDbContextAsync(Ct))
            await db.Documents.Where(d => d.Id == documentId).ExecuteDeleteAsync(Ct);

        var allowRefresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gatedWorkspace = new ResearchWorkspaceService(
            new GatedDatabaseFactory(databases, allowRefresh.Task),
            app.Services.GetRequiredService<DocumentSearch>(),
            app.Services.GetRequiredService<ArchiveBlobStore>(), TimeProvider.System);
        await using var context = AskContext(app, path, interactive: true, gatedWorkspace);
        await context.Services.GetRequiredService<ComponentStatePersistenceManager>().RestoreStateAsync(store);
        var page = context.Render<AskKennyPage>(p => p.AddCascadingValue(authentication));
        try
        {
            Assert.Contains("id=\"ask-question\"", page.Markup, StringComparison.Ordinal);
            Assert.Contains(notice, page.Markup, StringComparison.Ordinal);
            Assert.DoesNotContain("Opening the research workspace", page.Markup, StringComparison.Ordinal);
            if (scoped)
            {
                Assert.Contains("receipt", page.Markup, StringComparison.Ordinal);
                page.Find("#ask-question").Input("Synthetic question");
                Assert.True(page.Find("button[type=submit]").HasAttribute("disabled"));
            }
        }
        finally
        {
            allowRefresh.SetResult();
        }

        if (scoped)
        {
            page.WaitForAssertion(() =>
            {
                Assert.Contains("Current filtered result page", page.Markup, StringComparison.Ordinal);
                Assert.False(page.Find("button[type=submit]").HasAttribute("disabled"));
            });
        }
    }

    static BunitContext AskContext(KennyWebFactory app, string path, bool interactive, ResearchWorkspaceService? workspace = null)
    {
        var context = new BunitContext();
        context.Services.AddKennyLocalization();
        context.Services.AddSingleton(app.Services.GetRequiredService<AskKenny>());
        context.Services.AddSingleton(app.Services.GetRequiredService<DocumentEmbeddingIndexStatus>());
        context.Services.AddSingleton(app.Services.GetRequiredService<IOptionsMonitor<KennyOptions>>());
        context.Services.AddSingleton(TimeProvider.System);
        context.Services.AddSingleton(workspace ?? app.Services.GetRequiredService<ResearchWorkspaceService>());
        var stateManager = new ComponentStatePersistenceManager(NullLogger<ComponentStatePersistenceManager>.Instance);
        context.Services.AddSingleton(stateManager);
        context.Services.AddSingleton(stateManager.State);
        context.Services.AddSupplyValueFromPersistentComponentStateProvider();
        context.SetRendererInfo(new RendererInfo(interactive ? "Server" : "Static", interactive));
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(path);
        return context;
    }

    sealed class StateStore : IPersistentComponentStateStore
    {
        IDictionary<string, byte[]> _entries = new Dictionary<string, byte[]>();

        public Task<IDictionary<string, byte[]>> GetPersistedStateAsync() => Task.FromResult(_entries);

        public Task PersistStateAsync(IReadOnlyDictionary<string, byte[]> state)
        {
            _entries = new Dictionary<string, byte[]>(state);
            return Task.CompletedTask;
        }
    }

    sealed class GatedDatabaseFactory(IDbContextFactory<KennyDb> inner, Task ready) : IDbContextFactory<KennyDb>
    {
        public KennyDb CreateDbContext() => inner.CreateDbContext();

        public async Task<KennyDb> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            await ready.WaitAsync(cancellationToken);
            return await inner.CreateDbContextAsync(cancellationToken);
        }
    }

    static async Task<Guid> AddVisibleDocumentAsync(IDbContextFactory<KennyDb> databases)
    {
        await using var db = await databases.CreateDbContextAsync(Ct);
        db.Accounts.Add(new Account
        {
            Id = 42,
            Username = TestUser.Username,
            NormalizedUsername = "TESTER",
            DisplayName = "Test User",
            IsAdmin = true,
            SecurityStamp = "test",
        });
        var document = new Document
        {
            OwnerId = 42,
            Source = "synthetic",
            SourceItemId = "research",
            Title = "Synthetic receipt",
        };
        var page = new DocumentPage { Number = 1, SourceNumber = 1 };
        page.Texts.Add(new() { Engine = PageTextEngine.Embedded, Text = "Synthetic receipt EUR 10.00" });
        document.Pages.Add(page);
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        return document.Id;
    }
}
