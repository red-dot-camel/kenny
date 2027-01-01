using System.Net;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Bunit;
using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Data;
using Kenny.Core.Jobs;
using Kenny.Tests.Data;
using Kenny.Web;
using Kenny.Web.Access;
using Kenny.Web.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Web;

public sealed class InboxTests
{
    static readonly Dictionary<string, string?> Settings = new()
    {
        ["Kenny:Paperless:Url"] = "http://paperless-dev-webserver-1:8000",
        ["Kenny:Ocr:TestDocumentsOnly"] = "true",
    };

    static CancellationToken Ct => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task Global_navigation_counts_only_actionable_work_and_keeps_account_actions_in_menu()
    {
        await using var app = new KennyWebFactory(Settings);
        using var client = app.CreateClient();
        var parser = new HtmlParser();

        var emptyHtml = await client.GetStringAsync(new Uri("/inbox", UriKind.Relative), Ct);
        var empty = await parser.ParseDocumentAsync(emptyHtml, Ct);
        var emptyNav = Assert.Single(empty.QuerySelectorAll("nav[aria-label='Kenny']"));
        var emptyInbox = Assert.Single(emptyNav.QuerySelectorAll("a[href='inbox']"));
        Assert.Equal("Inbox", emptyInbox.TextContent.Trim());
        Assert.Empty(emptyInbox.QuerySelectorAll("span:not(.hidden)"));
        Assert.Equal(["", "inbox", "research", "ask", "inbox/history", "trash"],
            emptyNav.QuerySelectorAll("a").Select(link => link.GetAttribute("href")));
        foreach (var (href, label) in new[] { ("inbox/history", "Filing history"), ("trash", "Trash") })
        {
            var icon = Assert.Single(emptyNav.QuerySelectorAll($"a[href='{href}']"));
            Assert.Equal(label, icon.GetAttribute("aria-label"));
            Assert.Equal(label, icon.GetAttribute("title"));
            Assert.Single(icon.QuerySelectorAll("svg[aria-hidden='true']"));
        }
        Assert.Single(empty.QuerySelectorAll("header a[href='help']"));
        Assert.Equal("page", emptyInbox.GetAttribute("aria-current"));
        Assert.Empty(emptyNav.QuerySelectorAll("a[href='continue']"));
        Assert.Contains("Beta", empty.QuerySelector("header")?.TextContent, StringComparison.Ordinal);
        Assert.Contains(BuildInformation.Current.Version ?? "", empty.QuerySelector("header")?.TextContent ?? "", StringComparison.Ordinal);
        Assert.Contains("z-30", empty.QuerySelector("header")?.ClassName, StringComparison.Ordinal);
        var betaBadge = Assert.Single(empty.QuerySelectorAll("header a[href=''] span.text-lagoon-700"));
        Assert.Contains("bg-lagoon-100", betaBadge.ClassName, StringComparison.Ordinal);
        Assert.Contains("text-lagoon-700", betaBadge.ClassName, StringComparison.Ordinal);
        Assert.DoesNotContain("bg-coral-", betaBadge.ClassName, StringComparison.Ordinal);
        Assert.DoesNotContain("Review next document", empty.Body?.TextContent, StringComparison.Ordinal);
        var menu = Assert.Single(empty.QuerySelectorAll("header details"));
        Assert.Single(menu.QuerySelectorAll("summary"));
        Assert.Equal(["account", "privacy-ai", "settings", "help"], menu.QuerySelectorAll("a").Select(link => link.GetAttribute("href")));
        Assert.Single(menu.QuerySelectorAll("form[method='post'][action='sign-out']"));
        var emptyTabs = await InboxTabsAsync(parser, emptyHtml);
        Assert.Equal("Filing history", Assert.Single(emptyTabs.QuerySelectorAll("a[href='inbox/history']")).TextContent.Trim());
        Assert.All(emptyTabs.QuerySelectorAll("a"), tab => Assert.Empty(tab.QuerySelectorAll("span")));
        Assert.Contains("All caught up!", emptyHtml, StringComparison.Ordinal);
        Assert.Contains("img/kenny-sleep", emptyHtml, StringComparison.Ordinal);

        await AddAsync(app, JobState.Review);
        await AddAsync(app, JobState.Failed);
        await AddAsync(app, JobState.Processing);

        var populatedHtml = await client.GetStringAsync(new Uri("/inbox", UriKind.Relative), Ct);
        var populated = await parser.ParseDocumentAsync(populatedHtml, Ct);
        var nav = Assert.Single(populated.QuerySelectorAll("nav[aria-label='Kenny']"));
        var inbox = Assert.Single(nav.QuerySelectorAll("a[href='inbox']"));
        Assert.Equal("2", Assert.Single(inbox.QuerySelectorAll("span:not(.hidden)")).TextContent);
        var tabs = await InboxTabsAsync(parser, populatedHtml);
        Assert.Equal("3", Assert.Single(Assert.Single(tabs.QuerySelectorAll("a[href='inbox']")).QuerySelectorAll("span")).TextContent);
        Assert.Equal("1", Assert.Single(Assert.Single(tabs.QuerySelectorAll("a[href='inbox/ready']")).QuerySelectorAll("span")).TextContent);
        Assert.Equal("1", Assert.Single(Assert.Single(tabs.QuerySelectorAll("a[href='inbox/processing']")).QuerySelectorAll("span")).TextContent);
        Assert.Equal("1", Assert.Single(Assert.Single(tabs.QuerySelectorAll("a[href='inbox/attention']")).QuerySelectorAll("span")).TextContent);
        Assert.DoesNotContain("@Count", nav.TextContent, StringComparison.Ordinal);
        Assert.Contains("href=\"continue\" class=\"btn btn-primary no-underline hover:no-underline\">Review next document</a>",
            populatedHtml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Inbox_tabs_separate_unfinished_work_and_keep_legacy_links_working()
    {
        await using var app = new KennyWebFactory(Settings);
        var ready = await AddAsync(app, JobState.Review);
        var failed = await AddAsync(app, JobState.Failed);
        var processing = await AddAsync(app, JobState.Processing);
        var scanning = await AddAsync(app, JobState.Scanning);
        var done = await AddAsync(app, JobState.Done);
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            db.Documents.Add(new Kenny.Core.Documents.Document
            {
                OwnerId = 42,
                Source = "scan",
                SourceItemId = done.Id,
                Title = "Synthetic document",
            });
            await db.SaveChangesAsync(Ct);
        }
        using var client = app.CreateClient();

        var all = await client.GetStringAsync(new Uri("/inbox", UriKind.Relative), Ct);
        var readyView = await client.GetStringAsync(new Uri("/inbox/ready", UriKind.Relative), Ct);
        var attention = await client.GetStringAsync(new Uri("/inbox/attention", UriKind.Relative), Ct);
        var processingView = await client.GetStringAsync(new Uri("/inbox/processing", UriKind.Relative), Ct);
        var needsYou = await client.GetStringAsync(new Uri("/inbox/needs-you", UriKind.Relative), Ct);
        var working = await client.GetStringAsync(new Uri("/inbox/working", UriKind.Relative), Ct);
        var history = await client.GetStringAsync(new Uri("/inbox/history", UriKind.Relative), Ct);

        Assert.Contains($"jobs/{ready.Id}", all, StringComparison.Ordinal);
        Assert.Contains($"jobs/{failed.Id}", all, StringComparison.Ordinal);
        Assert.Contains($"jobs/{processing.Id}", all, StringComparison.Ordinal);
        Assert.Contains($"jobs/{scanning.Id}", all, StringComparison.Ordinal);
        Assert.DoesNotContain($"jobs/{done.Id}", all, StringComparison.Ordinal);
        Assert.Contains($"jobs/{ready.Id}", readyView, StringComparison.Ordinal);
        Assert.DoesNotContain($"jobs/{failed.Id}", readyView, StringComparison.Ordinal);
        Assert.Contains($"jobs/{failed.Id}", attention, StringComparison.Ordinal);
        Assert.DoesNotContain($"jobs/{processing.Id}", attention, StringComparison.Ordinal);
        Assert.Contains($"jobs/{processing.Id}", processingView, StringComparison.Ordinal);
        Assert.Contains($"jobs/{scanning.Id}", processingView, StringComparison.Ordinal);
        Assert.Contains("Scanning", processingView, StringComparison.Ordinal);
        Assert.Contains($"jobs/{ready.Id}", needsYou, StringComparison.Ordinal);
        Assert.Contains($"jobs/{failed.Id}", needsYou, StringComparison.Ordinal);
        Assert.DoesNotContain($"jobs/{processing.Id}", needsYou, StringComparison.Ordinal);
        Assert.Contains($"jobs/{processing.Id}", working, StringComparison.Ordinal);
        Assert.Contains($"jobs/{done.Id}", history, StringComparison.Ordinal);
        Assert.DoesNotContain($"jobs/{ready.Id}", history, StringComparison.Ordinal);
        var historyDocument = await new HtmlParser().ParseDocumentAsync(history, Ct);
        var historyNav = Assert.Single(historyDocument.QuerySelectorAll("nav[aria-label='Kenny']"));
        Assert.Equal("page", Assert.Single(historyNav.QuerySelectorAll("a[href='inbox/history']")).GetAttribute("aria-current"));
        Assert.Null(Assert.Single(historyNav.QuerySelectorAll("a[href='inbox']")).GetAttribute("aria-current"));
        var unknown = await client.GetStringAsync(new Uri("/inbox/unknown", UriKind.Relative), Ct);
        Assert.Contains("This inbox view does not exist", unknown, StringComparison.Ordinal);
        Assert.DoesNotContain($"jobs/{done.Id}", unknown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Continue_resumes_the_oldest_ready_job_without_a_browser_returning_to_the_list()
    {
        await using var app = new KennyWebFactory(Settings);
        var now = DateTimeOffset.UtcNow;
        var first = await AddAsync(app, JobState.Review, now.AddMinutes(-2));
        await AddAsync(app, JobState.Review, now);
        await AddAsync(app, JobState.Processing, now.AddMinutes(-5));
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(new Uri("/continue", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/jobs/{first.Id}", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Continue_returns_to_needs_you_when_no_review_job_is_ready()
    {
        await using var app = new KennyWebFactory(Settings);
        await AddAsync(app, JobState.Processing);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(new Uri("/continue", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/inbox/needs-you", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Home_activity_updates_when_jobs_change_and_keeps_mixed_states_visible()
    {
        await using var app = new KennyWebFactory(Settings);
        using var context = new BunitContext();
        context.Services.AddKennyLocalization();
        context.Services.AddSingleton(app.Services.GetRequiredService<JobInbox>());
        context.Services.AddSingleton(app.Services.GetRequiredService<JobAccess>());
        context.Services.AddSingleton(app.Services.GetRequiredService<JobEvents>());
        context.SetRendererInfo(new RendererInfo("Server", true));
        var activity = context.Render<HomeActivity>(p => p.AddCascadingValue(TestAuthentication()));
        var badge = context.Render<InboxBadge>(p => p.AddCascadingValue(TestAuthentication()));
        activity.WaitForAssertion(() => Assert.DoesNotContain("Inbox activity", activity.Markup, StringComparison.Ordinal));
        badge.WaitForAssertion(() => Assert.DoesNotContain("<span", badge.Markup, StringComparison.Ordinal));

        await AddAsync(app, JobState.Review);
        await AddAsync(app, JobState.Processing);
        await AddAsync(app, JobState.Scanning);
        var failed = await AddAsync(app, JobState.Failed);
        await app.Services.GetRequiredService<JobStore>().UpdateAsync(failed.Id, j => j.AnalysisProblem = AnalysisProblem.DailyLimit, Ct);

        activity.WaitForAssertion(() =>
        {
            Assert.Contains("1 ready for review", activity.Markup, StringComparison.Ordinal);
            Assert.Contains("1 processing", activity.Markup, StringComparison.Ordinal);
            Assert.Contains("1 scanning", activity.Markup, StringComparison.Ordinal);
            Assert.Contains("1 needs attention", activity.Markup, StringComparison.Ordinal);
            Assert.Contains("AI processing was limited", activity.Markup, StringComparison.Ordinal);
            Assert.Contains("href=\"continue\"", activity.Markup, StringComparison.Ordinal);
            Assert.Contains("inbox/attention", activity.Markup, StringComparison.Ordinal);
            Assert.Contains("privacy-ai/usage", activity.Markup, StringComparison.Ordinal);
        });
        badge.WaitForAssertion(() => Assert.Contains(">2</span>", badge.Markup, StringComparison.Ordinal));

        await app.Services.GetRequiredService<JobStore>().UpdateAsync(failed.Id, j => j.State = JobState.Processing, Ct);
        badge.WaitForAssertion(() => Assert.Contains(">1</span>", badge.Markup, StringComparison.Ordinal));
        activity.WaitForAssertion(() =>
        {
            Assert.Contains("2 processing", activity.Markup, StringComparison.Ordinal);
            Assert.DoesNotContain("needs attention", activity.Markup, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Interactive_inbox_views_start_with_the_prerendered_inbox_instead_of_blanking_it()
    {
        await using var app = new KennyWebFactory(Settings);
        var review = await AddAsync(app, JobState.Review);
        var failed = await AddAsync(app, JobState.Failed);
        var store = new MemoryStateStore();

        using (var prerendering = InboxContext(app, interactive: false))
        {
            var badge = prerendering.Render<InboxBadge>(p => p.AddCascadingValue(TestAuthentication()));
            var activity = prerendering.Render<HomeActivity>(p => p.AddCascadingValue(TestAuthentication()));
            badge.WaitForAssertion(() => Assert.Contains(">2</span>", badge.Markup, StringComparison.Ordinal));
            activity.WaitForAssertion(() => Assert.Contains("1 ready for review", activity.Markup, StringComparison.Ordinal));
            await prerendering.Services.GetRequiredService<ComponentStatePersistenceManager>()
                .PersistStateAsync(store, prerendering.Renderer);
        }

        // The inbox changes before the circuit starts; the interactive views catch up after showing the handed-over state.
        var jobs = app.Services.GetRequiredService<JobStore>();
        await jobs.UpdateAsync(review.Id, j => j.State = JobState.Cancelled, Ct);
        await jobs.UpdateAsync(failed.Id, j => j.State = JobState.Cancelled, Ct);
        var allowRefresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        var events = app.Services.GetRequiredService<JobEvents>();
        var gatedInbox = new JobInbox(new JobStore(new GatedDatabaseFactory(databases, allowRefresh.Task), events, TimeProvider.System));
        using var interactive = InboxContext(app, interactive: true, gatedInbox);
        await interactive.Services.GetRequiredService<ComponentStatePersistenceManager>()
            .RestoreStateAsync(store, RestoreContext.InitialValue);

        var restoredBadge = interactive.Render<InboxBadge>(p => p.AddCascadingValue(TestAuthentication()));
        var restoredActivity = interactive.Render<HomeActivity>(p => p.AddCascadingValue(TestAuthentication()));
        try
        {
            restoredBadge.WaitForAssertion(() => Assert.Contains(">2</span>", restoredBadge.Markup, StringComparison.Ordinal));
            restoredActivity.WaitForAssertion(() =>
            {
                Assert.Contains("1 ready for review", restoredActivity.Markup, StringComparison.Ordinal);
                Assert.Contains("1 needs attention", restoredActivity.Markup, StringComparison.Ordinal);
            });
        }
        finally
        {
            allowRefresh.SetResult();
        }

        restoredBadge.WaitForAssertion(() => Assert.DoesNotContain("<span", restoredBadge.Markup, StringComparison.Ordinal));
        restoredActivity.WaitForAssertion(() => Assert.DoesNotContain("Inbox activity", restoredActivity.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Interactive_inbox_rechecks_prerendered_visibility_before_showing_it()
    {
        await using var app = new KennyWebFactory(Settings);
        var restricted = await AddAsync(app, JobState.Review);
        await AddAsync(app, JobState.Review);
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        var documentId = Guid.NewGuid();
        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            db.Accounts.Add(new Account
            {
                Id = 43,
                Username = "other",
                NormalizedUsername = "OTHER",
                DisplayName = "Other",
                SecurityStamp = "other",
            });
            db.Documents.Add(new Kenny.Core.Documents.Document
            {
                Id = documentId,
                OwnerId = 43,
                Source = "scan",
                SourceItemId = restricted.Id,
                HouseholdVisible = true,
                Title = "Synthetic document",
            });
            await db.SaveChangesAsync(Ct);
        }
        var store = new MemoryStateStore();
        using (var prerendering = InboxContext(app, interactive: false))
        {
            var badge = prerendering.Render<InboxBadge>(p => p.AddCascadingValue(TestAuthentication()));
            badge.WaitForAssertion(() => Assert.Contains(">2</span>", badge.Markup, StringComparison.Ordinal));
            await prerendering.Services.GetRequiredService<ComponentStatePersistenceManager>()
                .PersistStateAsync(store, prerendering.Renderer);
        }
        await using (var db = await databases.CreateDbContextAsync(Ct))
            await db.Documents.Where(d => d.Id == documentId)
                .ExecuteUpdateAsync(set => set.SetProperty(d => d.HouseholdVisible, false), Ct);

        var allowRefresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var events = app.Services.GetRequiredService<JobEvents>();
        var gatedInbox = new JobInbox(new JobStore(new GatedDatabaseFactory(databases, allowRefresh.Task), events, TimeProvider.System));
        using var interactive = InboxContext(app, interactive: true, gatedInbox);
        await interactive.Services.GetRequiredService<ComponentStatePersistenceManager>()
            .RestoreStateAsync(store, RestoreContext.InitialValue);
        var badgeAfterChange = interactive.Render<InboxBadge>(p => p.AddCascadingValue(TestAuthentication()));
        try
        {
            badgeAfterChange.WaitForAssertion(() => Assert.Contains(">1</span>", badgeAfterChange.Markup, StringComparison.Ordinal));
            Assert.DoesNotContain(">2</span>", badgeAfterChange.Markup, StringComparison.Ordinal);
        }
        finally
        {
            allowRefresh.SetResult();
        }
    }

    [Fact]
    public async Task Interactive_badge_does_not_render_empty_while_rechecking_the_handoff()
    {
        await using var app = new KennyWebFactory(Settings);
        await AddAsync(app, JobState.Review);
        var store = new MemoryStateStore();
        using (var prerendering = InboxContext(app, interactive: false))
        {
            var badge = prerendering.Render<InboxBadge>(p => p.AddCascadingValue(TestAuthentication()));
            badge.WaitForAssertion(() => Assert.Contains(">1</span>", badge.Markup, StringComparison.Ordinal));
            await prerendering.Services.GetRequiredService<ComponentStatePersistenceManager>()
                .PersistStateAsync(store, prerendering.Renderer);
        }

        var allowAccess = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        var gatedAccess = new JobAccess(new GatedDatabaseFactory(databases, allowAccess.Task));
        using var interactive = InboxContext(app, interactive: true, access: gatedAccess);
        await interactive.Services.GetRequiredService<ComponentStatePersistenceManager>()
            .RestoreStateAsync(store, RestoreContext.InitialValue);
        var restored = interactive.Render<InboxBadge>(p => p.AddCascadingValue(TestAuthentication()));
        try
        {
            Assert.Equal(0, restored.RenderCount);
        }
        finally
        {
            allowAccess.TrySetResult();
        }
        restored.WaitForAssertion(() => Assert.Contains(">1</span>", restored.Markup, StringComparison.Ordinal));
    }

    static BunitContext InboxContext(KennyWebFactory app, bool interactive, JobInbox? inbox = null, JobAccess? access = null)
    {
        var context = new BunitContext();
        context.Services.AddKennyLocalization();
        context.Services.AddSingleton(inbox ?? app.Services.GetRequiredService<JobInbox>());
        context.Services.AddSingleton(access ?? app.Services.GetRequiredService<JobAccess>());
        context.Services.AddSingleton(app.Services.GetRequiredService<JobEvents>());
        context.Services.AddSingleton<PersistentComponentStateSerializer<JobInboxSnapshot>, InboxSnapshotSerializer>();
        context.Services.AddSingleton<ComponentStatePersistenceManager>();
        context.Services.AddSingleton(services => services.GetRequiredService<ComponentStatePersistenceManager>().State);
        context.Services.AddSupplyValueFromPersistentComponentStateProvider();
        context.SetRendererInfo(new RendererInfo(interactive ? "Server" : "Static", interactive));
        return context;
    }

    static Task<AuthenticationState> TestAuthentication() => Task.FromResult(new AuthenticationState(
        KennyClaims.Principal(new SignedInUser(42, TestUser.Username, "Test User", true, "test"))));

    sealed class MemoryStateStore : IPersistentComponentStateStore
    {
        IDictionary<string, byte[]> _state = new Dictionary<string, byte[]>();

        public Task<IDictionary<string, byte[]>> GetPersistedStateAsync() => Task.FromResult(_state);

        public Task PersistStateAsync(IReadOnlyDictionary<string, byte[]> state)
        {
            _state = new Dictionary<string, byte[]>(state);
            return Task.CompletedTask;
        }
    }

    static async Task<Job> AddAsync(KennyWebFactory app, JobState state, DateTimeOffset? created = null)
    {
        await TestUser.EnsureAccountAsync(app, Ct);
        var time = created ?? DateTimeOffset.UtcNow;
        return await app.Services.GetRequiredService<JobStore>().AddAsync(new Job
        {
            Id = JobFolders.NewId(),
            User = "tester",
            Scanner = "Synthetic scanner",
            Preset = "page-by-page",
            State = state,
            Created = time,
            Updated = time,
            Reviewed = state == JobState.Done ? time : null,
        }, Ct);
    }

    static async Task<IElement> InboxTabsAsync(HtmlParser parser, string html)
    {
        var start = html.IndexOf("<nav aria-label=\"Inbox views\"", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var document = await parser.ParseDocumentAsync(html[start..], Ct);
        return Assert.Single(document.QuerySelectorAll("nav[aria-label='Inbox views']"));
    }
}
