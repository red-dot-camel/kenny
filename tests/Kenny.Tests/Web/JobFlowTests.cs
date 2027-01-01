using System.Net;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using Bunit;
using ImageMagick;
using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Escl;
using Kenny.Core.Jobs;
using Kenny.Core.Tags;
using Kenny.Tests.Escl;
using Kenny.Tests.Jobs;
using Kenny.Tests.Ocr;
using Kenny.Web;
using Kenny.Web.Access;
using Kenny.Web.Components.Pages;
using Kenny.Web.Components.Review;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kenny.Tests.Web;

public sealed partial class JobFlowTests
{
    static readonly Dictionary<string, string?> Settings = new()
    {
        ["Kenny:Paperless:Url"] = "http://paperless-dev-webserver-1:8000",
        ["Kenny:Ocr:TestDocumentsOnly"] = "true",
        ["Kenny:Scanners:0:Name"] = "Test scanner",
        ["Kenny:Scanners:0:Url"] = "http://fake-scanner",
    };

    static CancellationToken Ct => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task Review_save_shortcut_commits_pending_tag_without_accepting()
    {
        await using var app = new KennyWebFactory(Settings);
        var id = await SeedJobAsync(app, JobState.Review, new ReviewDraft { Title = "Synthetic title" });
        var drafts = app.Services.GetRequiredService<ReviewDrafts>();
        var store = app.Services.GetRequiredService<JobStore>();
        using var context = new BunitContext();
        var page = RenderReviewPage(context, app, id);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#tag")));

        await page.Find("#tag").InputAsync("Synthetic tag");
        var queue = page.FindComponent<ReviewQueueBar>();
        await queue.InvokeAsync(() => queue.Instance.Shortcut("save"));

        var opened = await drafts.OpenAsync(id, Ct);
        Assert.Contains("Synthetic tag", opened.Draft?.Tags ?? []);
        Assert.Equal(JobState.Review, (await store.GetAsync(id, Ct))?.State);
    }

    [Fact]
    public async Task New_review_defaults_to_household_visibility_and_saves_an_explicit_private_choice()
    {
        await using var app = new KennyWebFactory(Settings);
        var id = await SeedJobAsync(app, JobState.Review, new ReviewDraft { Title = "Synthetic title" });
        var drafts = app.Services.GetRequiredService<ReviewDrafts>();
        using var context = new BunitContext();
        var page = RenderReviewPage(context, app, id);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#job-visibility")));
        Assert.Equal("true", page.Find("#job-visibility").GetAttribute("value"));

        await page.Find("#job-visibility").ChangeAsync("false");

        var opened = await drafts.OpenAsync(id, Ct);
        Assert.False(opened.Draft?.HouseholdVisible);
    }

    [Fact]
    public async Task Open_review_cannot_save_after_visibility_is_revoked()
    {
        await using var app = new KennyWebFactory(Settings);
        var id = await SeedJobAsync(app, JobState.Review, new ReviewDraft { Title = "Synthetic title", HouseholdVisible = true });
        var documentId = Guid.NewGuid();
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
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
            db.Documents.Add(new Document
            {
                Id = documentId,
                OwnerId = 43,
                Source = "scan",
                SourceItemId = id,
                HouseholdVisible = true,
                Title = "Synthetic document",
            });
            await db.SaveChangesAsync(Ct);
        }
        using var context = new BunitContext();
        var page = RenderReviewPage(context, app, id);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#job-visibility")));

        await using (var db = await databases.CreateDbContextAsync(Ct))
            await db.Documents.Where(d => d.Id == documentId)
                .ExecuteUpdateAsync(set => set.SetProperty(d => d.HouseholdVisible, false), Ct);
        await page.Find("#job-visibility").ChangeAsync("false");

        var draft = await app.Services.GetRequiredService<ReviewDrafts>().GetAsync(id, Ct);
        Assert.True(draft?.HouseholdVisible);
        page.WaitForAssertion(() => Assert.DoesNotContain("Synthetic title", page.Markup, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task Draft_save_waiting_for_access_revocation_rechecks_before_writing(bool visibilityChange, bool skip)
    {
        await using var app = new KennyWebFactory(Settings);
        var id = await SeedJobAsync(app, JobState.Review, new ReviewDraft { Title = "Synthetic title", HouseholdVisible = true });
        var documentId = Guid.NewGuid();
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await using (var setup = await databases.CreateDbContextAsync(Ct))
        {
            setup.Accounts.Add(new Account
            {
                Id = 43,
                Username = "other",
                NormalizedUsername = "OTHER",
                DisplayName = "Other",
                SecurityStamp = "other",
            });
            setup.Documents.Add(new Document
            {
                Id = documentId,
                OwnerId = 43,
                Source = "scan",
                SourceItemId = id,
                HouseholdVisible = true,
                Title = "Synthetic document",
            });
            await setup.SaveChangesAsync(Ct);
        }
        var drafts = app.Services.GetRequiredService<ReviewDrafts>();
        var draft = Assert.IsType<ReviewDraft>(await drafts.GetAsync(id, Ct));
        draft.HouseholdVisible = false;
        var caller = new SignedInUser(42, TestUser.Username, "Test User", true, "test");
        var access = app.Services.GetRequiredService<JobAccess>();
        await using var db = await databases.CreateDbContextAsync(Ct);
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        if (visibilityChange)
            await db.Documents.Where(d => d.Id == documentId)
                .ExecuteUpdateAsync(set => set.SetProperty(d => d.HouseholdVisible, false), Ct);
        else
            await db.Accounts.Where(a => a.Id == caller.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.SecurityStamp, "revoked"), Ct);

        async Task<bool> AttemptAsync()
        {
            if (!skip)
                return await drafts.SaveForAsync(id, draft, caller, access, Ct) is null;
            var result = await app.Services.GetRequiredService<ReviewNavigator>().SkipForAsync(id, draft, caller, access, Ct);
            return result is { Outcome: ReviewQueueOutcome.Refused, Command: JobCommandResult.NotFound };
        }

        var save = AttemptAsync();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        await using var observer = await databases.CreateDbContextAsync(Ct);
        while (!await observer.Database.SqlQueryRaw<bool>("""
            SELECT EXISTS (
                SELECT 1 FROM pg_stat_activity
                WHERE datname = current_database() AND wait_event_type = 'Lock'
                    AND query LIKE '%FOR SHARE%'
            ) AS "Value"
            """).SingleAsync(Ct))
        {
            Assert.False(save.IsCompleted, "The save completed before the pending revocation was released.");
            Assert.True(DateTime.UtcNow < deadline, "The save did not wait for the revocation.");
            await Task.Delay(20, Ct);
        }
        await transaction.CommitAsync(Ct);

        Assert.True(await save.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.True((await drafts.GetAsync(id, Ct))?.HouseholdVisible);
    }

    [Theory]
    [InlineData("analysis")]
    [InlineData("processing")]
    [InlineData("scan")]
    [InlineData("finish")]
    [InlineData("tags")]
    [InlineData("cancel")]
    public async Task Job_command_waiting_for_visibility_revocation_keeps_files_and_state(string command)
    {
        using var mistral = new MistralMock();
        using var key = new TempFolder();
        var keyFile = Path.Combine(key.Path, "mistral_key");
        await File.WriteAllTextAsync(keyFile, "synthetic", Ct);
        await using var app = new KennyWebFactory(new Dictionary<string, string?>(Settings)
        {
            ["Kenny:Mistral:Url"] = mistral.Url,
            ["Kenny:Mistral:KeyFile"] = keyFile,
        });
        var state = command switch
        {
            "analysis" or "tags" => JobState.Review,
            "processing" or "cancel" => JobState.Failed,
            _ => JobState.Scanning,
        };
        var id = await SeedJobAsync(app, state, new ReviewDraft { Title = "Synthetic title" });
        var folders = app.Services.GetRequiredService<JobFolders>();
        await folders.WriteTextAsync(id, JobFolders.AiReply, "synthetic", Ct);
        await folders.WriteAsync(id, JobFolders.DocumentPdf, [1, 2, 3], Ct);
        if (state != JobState.Review)
            await folders.WriteTextAsync(id, JobFolders.ReviewDraft, "synthetic", Ct);
        await folders.WritePageAsync(id, 1, [1, 2, 3], "image/jpeg", Ct);
        var documentId = Guid.NewGuid();
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await using (var setup = await databases.CreateDbContextAsync(Ct))
        {
            setup.Accounts.Add(new Account
            {
                Id = 43,
                Username = "other",
                NormalizedUsername = "OTHER",
                DisplayName = "Other",
                SecurityStamp = "other",
            });
            setup.Documents.Add(new Document
            {
                Id = documentId,
                OwnerId = 43,
                Source = "scan",
                SourceItemId = id,
                HouseholdVisible = true,
                Title = "Synthetic document",
            });
            await setup.SaveChangesAsync(Ct);
        }
        await using var db = await databases.CreateDbContextAsync(Ct);
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        await db.Documents.Where(document => document.Id == documentId)
            .ExecuteUpdateAsync(set => set.SetProperty(document => document.HouseholdVisible, false), Ct);
        var runner = app.Services.GetRequiredService<JobRunner>();
        var access = app.Services.GetRequiredService<JobAccess>();
        var caller = new SignedInUser(42, TestUser.Username, "Test User", true, "test");
        var restart = command switch
        {
            "analysis" => runner.AnalyseAgainForAsync(id, caller, access, Ct),
            "processing" => runner.ProcessAgainForAsync(id, caller, access, Ct),
            "scan" => runner.ScanForAsync(id, ScanAction.Next, caller, access, Ct),
            "finish" => runner.FinishScanningForAsync(id, caller, access, Ct),
            "tags" => runner.SuggestTagsAgainForAsync(id, caller, access, Ct),
            "cancel" => runner.CancelForAsync(id, caller, access, Ct),
            _ => throw new InvalidOperationException("Unknown test command."),
        };
        await using var observer = await databases.CreateDbContextAsync(Ct);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!await observer.Database.SqlQueryRaw<bool>("""
            SELECT EXISTS (
                SELECT 1 FROM pg_stat_activity
                WHERE datname = current_database() AND wait_event_type = 'Lock'
                    AND query LIKE '%FOR SHARE%'
            ) AS "Value"
            """).SingleAsync(Ct))
        {
            Assert.False(restart.IsCompleted, "The restart completed before the pending revocation.");
            Assert.True(DateTime.UtcNow < deadline, "The restart did not wait for the pending revocation.");
            await Task.Delay(20, Ct);
        }
        await transaction.CommitAsync(Ct);

        Assert.Equal(JobCommandResult.NotFound, await restart.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.Equal(state, (await app.Services.GetRequiredService<JobStore>().GetAsync(id, Ct))?.State);
        Assert.True(folders.Exists(id, JobFolders.AiReply));
        Assert.True(folders.Exists(id, JobFolders.DocumentPdf));
        Assert.True(folders.Exists(id, JobFolders.ReviewDraft));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Review_open_and_preload_refresh_recheck_visibility_before_reading(bool refresh)
    {
        await using var app = new KennyWebFactory(Settings);
        var id = await SeedJobAsync(app, JobState.Review);
        var folders = app.Services.GetRequiredService<JobFolders>();
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        var documentId = Guid.NewGuid();
        await using (var setup = await databases.CreateDbContextAsync(Ct))
        {
            setup.Accounts.Add(new Account
            {
                Id = 43,
                Username = "other",
                NormalizedUsername = "OTHER",
                DisplayName = "Other",
                SecurityStamp = "other",
            });
            setup.Documents.Add(new Document
            {
                Id = documentId,
                OwnerId = 43,
                Source = "scan",
                SourceItemId = id,
                HouseholdVisible = true,
                Title = "Synthetic document",
            });
            await setup.SaveChangesAsync(Ct);
        }
        var queue = app.Services.GetRequiredService<ReviewNavigator>();
        var access = app.Services.GetRequiredService<JobAccess>();
        var caller = new SignedInUser(42, TestUser.Username, "Test User", true, "test");
        var snapshot = refresh ? await queue.OpenForAsync(id, caller, access, Ct) : null;
        if (refresh)
            Assert.NotNull(snapshot);
        await using var db = await databases.CreateDbContextAsync(Ct);
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        await db.Documents.Where(document => document.Id == documentId)
            .ExecuteUpdateAsync(set => set.SetProperty(document => document.HouseholdVisible, false), Ct);
        var opened = snapshot is null
            ? queue.OpenForAsync(id, caller, access, Ct)
            : queue.RefreshForAsync(snapshot, caller, access, Ct);
        await using var observer = await databases.CreateDbContextAsync(Ct);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!await observer.Database.SqlQueryRaw<bool>("""
            SELECT EXISTS (
                SELECT 1 FROM pg_stat_activity
                WHERE datname = current_database() AND wait_event_type = 'Lock'
                    AND query LIKE '%FOR SHARE%'
            ) AS "Value"
            """).SingleAsync(Ct))
        {
            Assert.False(opened.IsCompleted, "The review opened before the pending revocation.");
            Assert.True(DateTime.UtcNow < deadline, "The review did not wait for the pending revocation.");
            await Task.Delay(20, Ct);
        }
        await transaction.CommitAsync(Ct);

        Assert.Null(await opened.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        if (!refresh)
            Assert.False(folders.Exists(id, JobFolders.ReviewDraft));
    }

    [Fact]
    public async Task Skip_only_names_a_review_visible_to_the_caller()
    {
        await using var app = new KennyWebFactory(Settings);
        var id = await SeedJobAsync(app, JobState.Review, new ReviewDraft { Title = "Synthetic title" });
        var privateId = await SeedJobAsync(app, JobState.Review, new ReviewDraft { Title = "Synthetic private title" });
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<KennyDb>>().CreateDbContextAsync(Ct))
        {
            db.Accounts.Add(new Account
            {
                Id = 43,
                Username = "other",
                NormalizedUsername = "OTHER",
                DisplayName = "Other",
                SecurityStamp = "other",
            });
            db.Documents.Add(new Document
            {
                OwnerId = 43,
                Source = "scan",
                SourceItemId = privateId,
                Title = "Synthetic document",
            });
            await db.SaveChangesAsync(Ct);
        }
        var drafts = app.Services.GetRequiredService<ReviewDrafts>();
        var draft = Assert.IsType<ReviewDraft>(await drafts.GetAsync(id, Ct));
        var caller = new SignedInUser(42, TestUser.Username, "Test User", true, "test");

        var result = await app.Services.GetRequiredService<ReviewNavigator>()
            .SkipForAsync(id, draft, caller, app.Services.GetRequiredService<JobAccess>(), Ct);

        Assert.Equal(ReviewQueueOutcome.Finished, result.Outcome);
        Assert.Null(result.NextId);
        Assert.Equal(draft.Revision, (await drafts.GetAsync(id, Ct))?.Revision);
    }

    [Fact]
    public async Task Review_actions_keep_their_confirmations_and_can_be_cancelled()
    {
        await using var app = new KennyWebFactory(Settings);
        var id = await SeedJobAsync(app, JobState.Review, new ReviewDraft { Title = "Synthetic title" });
        using var context = new BunitContext();
        var page = RenderReviewPage(context, app, id);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#tag")));

        page.FindAll("button").Single(button => button.TextContent.Trim() == "Analyse again").Click();
        page.WaitForAssertion(() => Assert.Contains("Ask Mistral again?", page.Markup, StringComparison.Ordinal));
        page.FindAll("button").Single(button => button.TextContent.Trim() == "Keep").Click();
        page.WaitForAssertion(() => Assert.DoesNotContain("Ask Mistral again?", page.Markup, StringComparison.Ordinal));

        page.FindAll("button").Single(button => button.TextContent.Trim() == "Discard job").Click();
        page.WaitForAssertion(() => Assert.Contains("Discard this job and its scan?", page.Markup, StringComparison.Ordinal));
        page.FindAll("button").Single(button => button.TextContent.Trim() == "Keep").Click();
        page.WaitForAssertion(() => Assert.DoesNotContain("Discard this job and its scan?", page.Markup, StringComparison.Ordinal));
        Assert.Equal(JobState.Review, (await app.Services.GetRequiredService<JobStore>().GetAsync(id, Ct))?.State);
    }

    [Fact]
    public async Task No_ai_review_keeps_manual_metadata_and_hides_ai_actions()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>(Settings)
        {
            ["Kenny:Ai:Provider"] = AiProvider.None,
            ["Kenny:Ai:KeyFile"] = "",
        });
        var id = await SeedJobAsync(app, JobState.Review, new ReviewDraft());
        await app.Services.GetRequiredService<JobStore>()
            .UpdateAsync(id, job => job.AnalysisProblem = AnalysisProblem.Disabled, Ct);
        using var context = new BunitContext();
        var page = RenderReviewPage(context, app, id);

        page.WaitForAssertion(() =>
        {
            Assert.NotEmpty(page.FindAll("#title"));
            Assert.Contains("AI is disabled for this Kenny.", page.Markup, StringComparison.Ordinal);
            Assert.DoesNotContain("Analyse again", page.Markup, StringComparison.Ordinal);
            Assert.DoesNotContain("Suggest tags", page.Markup, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_failed_tagging_is_shown_and_repeating_it_fills_the_draft_but_never_restores_a_removed_tag()
    {
        using var mistral = new MistralMock();
        using var key = new TempFolder();
        var keyFile = Path.Combine(key.Path, "mistral_key");
        await File.WriteAllTextAsync(keyFile, "test-key", Ct);
        await using var app = new KennyWebFactory(new Dictionary<string, string?>(Settings)
        {
            ["Kenny:Mistral:Url"] = mistral.Url,
            ["Kenny:Mistral:KeyFile"] = keyFile,
        });
        await TestUser.EnsureAccountAsync(app, Ct);
        await app.Services.GetRequiredService<TagStore>().SaveAsync(new TagDraft(null, null,
            new TagDefinition("Familie Muster") { Subjects = [new TagSubject("Erika Muster", [])] }), Ct);
        var id = await SeedJobAsync(app, JobState.Review);
        var folders = app.Services.GetRequiredService<JobFolders>();
        await folders.WriteTextAsync(id, JobFolders.AiReply, MistralMock.ValidReply, Ct);
        await folders.WriteTextAsync(id, JobFolders.TesseractText, "Rechnung an Erika Muster", Ct);
        var store = app.Services.GetRequiredService<JobStore>();
        await store.UpdateAsync(id, job => job.TagProblem = AnalysisProblem.DailyLimit, Ct);
        var candidates = TaggingPrompt.Candidates(await app.Services.GetRequiredService<TagStore>().CatalogForJobAsync(id, Ct));
        var answer = MistralMock.ChatAnswer(System.Text.Json.JsonSerializer.Serialize(new
        {
            tags = candidates.Select(candidate => new
            {
                name = candidate.Name,
                tag = candidate.Name,
                urteil = candidate.Name == "Familie Muster" ? "ja" : "nein",
                grund = "Synthetic reason",
                beleg = candidate.Name == "Familie Muster" ? "Erika Muster" : "",
            }),
        }));
        mistral.Chat((200, answer), (200, answer));
        var drafts = app.Services.GetRequiredService<ReviewDrafts>();
        var runner = app.Services.GetRequiredService<JobRunner>();
        using var context = new BunitContext();
        var page = RenderReviewPage(context, app, id);
        var wait = TimeSpan.FromSeconds(20);
        page.WaitForAssertion(() => Assert.Contains("Tags could not be checked.", page.Find("[data-tag-status]").TextContent, StringComparison.Ordinal), wait);

        await page.InvokeAsync(() => page.Find("#suggest-tags").Click());
        page.WaitForAssertion(() =>
        {
            Assert.Contains("Remove Familie Muster", page.Markup, StringComparison.Ordinal);
            Assert.DoesNotContain("could not be checked", page.Find("[data-tag-status]").TextContent, StringComparison.Ordinal);
            Assert.Contains("✓ Saved", page.Markup, StringComparison.Ordinal);
        }, wait);
        Assert.Contains("Familie Muster", (await drafts.GetAsync(id, Ct))!.Tags);

        await page.InvokeAsync(() => page.Find("button[aria-label='Remove Familie Muster']").Click());
        page.WaitForAssertion(() =>
        {
            Assert.DoesNotContain("Remove Familie Muster", page.Markup, StringComparison.Ordinal);
            Assert.Contains("✓ Saved", page.Markup, StringComparison.Ordinal);
        }, wait);
        await page.InvokeAsync(() => page.Find("#suggest-tags").Click());
        page.WaitForAssertion(() =>
        {
            Assert.Equal(2, mistral.ChatRequests.Count);
            Assert.False(runner.IsTagging(id));
            Assert.NotNull(page.Find("#suggest-tags"));
        }, wait);

        var draft = await drafts.GetAsync(id, Ct);
        Assert.DoesNotContain("Familie Muster", draft!.Tags);
        Assert.Equal(["Familie Muster"], draft.RejectedTags);
    }

    static IRenderedComponent<JobPage> RenderReviewPage(BunitContext context, KennyWebFactory app, string id, bool interactive = false)
    {
        context.Services.AddKennyLocalization();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(app.Services.GetRequiredService<JobStore>());
        context.Services.AddSingleton(app.Services.GetRequiredService<JobAccess>());
        context.Services.AddSingleton(app.Services.GetRequiredService<JobInbox>());
        context.Services.AddSingleton(app.Services.GetRequiredService<JobRunner>());
        context.Services.AddSingleton(app.Services.GetRequiredService<JobFolders>());
        context.Services.AddSingleton(app.Services.GetRequiredService<JobEvents>());
        context.Services.AddSingleton(app.Services.GetRequiredService<JobAiProgressStore>());
        context.Services.AddSingleton(app.Services.GetRequiredService<DocumentReader>());
        context.Services.AddSingleton(app.Services.GetRequiredService<ReviewDrafts>());
        context.Services.AddSingleton(app.Services.GetRequiredService<ReviewNavigator>());
        context.Services.AddSingleton(app.Services.GetRequiredService<JobProcessor>());
        context.Services.AddSingleton(app.Services.GetRequiredService<IOptionsMonitor<KennyOptions>>());
        context.Services.AddSingleton(app.Services.GetRequiredService<DateDisplay>());
        context.Services.AddSingleton(app.Services.GetRequiredService<CorrespondentResolutionService>());
        context.Services.AddSingleton(app.Services.GetRequiredService<CorrespondentConsolidationService>());
        var caller = new SignedInUser(42, TestUser.Username, "Test User", true, "test");
        var authentication = Task.FromResult(new AuthenticationState(KennyClaims.Principal(caller)));
        if (interactive)
            context.Renderer.SetRendererInfo(new RendererInfo("Server", true));
        return context.Render<JobPage>(p => p.Add(c => c.Id, id).AddCascadingValue(authentication));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Done_job_shows_the_archive_identifier_only_when_visible(bool trash)
    {
        await using var scanner = new FakeScannerFactory();
        await using var app = new KennyWebFactory(Settings, scanner);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var id = JobFolders.NewId();
        var documentId = Guid.NewGuid();
        await app.Services.GetRequiredService<JobStore>().AddAsync(new Job
        {
            Id = id,
            User = TestUser.Username,
            Scanner = "Test scanner",
            Preset = "page-by-page",
            State = JobState.Done,
            DocumentId = documentId,
            ReviewedBy = TestUser.Username,
            Reviewed = DateTimeOffset.UtcNow,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        }, Ct);

        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            db.Accounts.Add(new Account
            {
                Id = 42,
                Username = TestUser.Username,
                NormalizedUsername = "TESTER",
                DisplayName = "Test User",
                IsAdmin = true,
                SecurityStamp = "test",
            });
            db.Accounts.Add(new Account
            {
                Id = 43,
                Username = "other",
                NormalizedUsername = "OTHER",
                DisplayName = "Other",
                SecurityStamp = "other",
            });
            db.Documents.Add(new Document
            {
                Id = documentId,
                OwnerId = 42,
                Source = "scan",
                SourceItemId = id,
                Title = "Synthetic filed scan",
            });
            await db.SaveChangesAsync(Ct);
        }

        var html = await client.GetStringAsync(new Uri($"/jobs/{id}", UriKind.Relative), Ct);

        Assert.Contains("Archive document", html, StringComparison.Ordinal);
        Assert.Contains(documentId.ToString(), html, StringComparison.Ordinal);
        Assert.DoesNotContain($"/documents/{documentId}", html, StringComparison.Ordinal);

        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            var document = db.Documents.Where(d => d.Id == documentId);
            if (trash)
                await document.ExecuteUpdateAsync(set => set.SetProperty(d => d.TrashedAt, DateTimeOffset.UtcNow), Ct);
            else
                await document.ExecuteUpdateAsync(set => set.SetProperty(d => d.OwnerId, 43), Ct);
        }
        var unavailable = await client.GetStringAsync(new Uri($"/jobs/{id}", UriKind.Relative), Ct);

        Assert.Contains("This job no longer exists.", unavailable, StringComparison.Ordinal);
        Assert.DoesNotContain(documentId.ToString(), unavailable, StringComparison.Ordinal);
        Assert.DoesNotContain("Synthetic filed scan", unavailable, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Job_files_and_history_follow_filed_document_visibility_even_if_job_update_was_lost()
    {
        await using var app = new KennyWebFactory(Settings);
        var id = JobFolders.NewId();
        var documentId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var store = app.Services.GetRequiredService<JobStore>();
        await store.AddAsync(new Job
        {
            Id = id,
            User = "other",
            Scanner = "Synthetic scanner",
            Preset = "page-by-page",
            Source = JobSource.Pdf,
            OriginalFileName = "synthetic-private-upload.pdf",
            State = JobState.Review,
            Pages = 1,
            Created = now,
            Updated = now,
        }, Ct);
        var folders = app.Services.GetRequiredService<JobFolders>();
        folders.Create(id);
        using var image = new MagickImage(MagickColors.White, 4, 4);
        var jpeg = image.ToByteArray(MagickFormat.Jpeg);
        await folders.WritePageAsync(id, 1, jpeg, "image/jpeg", Ct);
        await folders.WriteAsync(id, JobFolders.EnhancedPage(1), jpeg, Ct);
        await folders.WriteAsync(id, JobFolders.DocumentPdf, [1, 2, 3], Ct);
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            db.Accounts.Add(new Account
            {
                Id = 42,
                Username = TestUser.Username,
                NormalizedUsername = "TESTER",
                DisplayName = "Test User",
                SecurityStamp = "test",
            });
            db.Accounts.Add(new Account
            {
                Id = 43,
                Username = "other",
                NormalizedUsername = "OTHER",
                DisplayName = "Other",
                SecurityStamp = "other",
            });
            await db.SaveChangesAsync(Ct);
        }
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var access = app.Services.GetRequiredService<JobAccess>();
        var viewer = new SignedInUser(42, TestUser.Username, "Test User", true, "test");
        var owner = new SignedInUser(43, "other", "Other", false, "other");
        var paths = new[] { "pages/1", "thumbnails/1", "enhanced/1", "document.pdf" };
        Assert.NotNull(await access.GetAsync(id, viewer, Ct));
        Assert.Null(await access.GetAsync(id, null, Ct));
        Assert.Null(await access.GetAsync(id, viewer with { SecurityStamp = "stale" }, Ct));
        await using (var db = await databases.CreateDbContextAsync(Ct))
            await db.Accounts.Where(a => a.Id == viewer.Id).ExecuteUpdateAsync(set => set.SetProperty(a => a.Disabled, true), Ct);
        Assert.Null(await access.GetAsync(id, viewer, Ct));
        await using (var db = await databases.CreateDbContextAsync(Ct))
            await db.Accounts.Where(a => a.Id == viewer.Id).ExecuteUpdateAsync(set => set.SetProperty(a => a.Disabled, false), Ct);
        foreach (var path in paths)
        {
            using var response = await client.GetAsync(new Uri($"/jobs/{id}/{path}", UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            db.Documents.Add(new Document
            {
                Id = documentId,
                OwnerId = 43,
                Source = "scan",
                SourceItemId = id,
                Title = "Synthetic private document",
            });
            await db.SaveChangesAsync(Ct);
        }
        Assert.NotNull(await access.GetAsync(id, owner, Ct));
        Assert.Null(await access.GetAsync(id, viewer, Ct));
        foreach (var path in paths)
        {
            using var response = await client.GetAsync(new Uri($"/jobs/{id}/{path}", UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        await store.UpdateAsync(id, job => { job.State = JobState.Done; job.DocumentId = documentId; }, Ct);
        var history = await client.GetStringAsync(new Uri("/inbox/history", UriKind.Relative), Ct);
        Assert.DoesNotContain(id, history, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-private-upload.pdf", history, StringComparison.Ordinal);
        var page = await client.GetStringAsync(new Uri($"/jobs/{id}", UriKind.Relative), Ct);
        Assert.DoesNotContain("synthetic-private-upload.pdf", page, StringComparison.Ordinal);
        Assert.DoesNotContain(documentId.ToString(), page, StringComparison.Ordinal);

        await using (var db = await databases.CreateDbContextAsync(Ct))
            await db.Documents.Where(d => d.Id == documentId)
                .ExecuteUpdateAsync(set => set.SetProperty(d => d.HouseholdVisible, true), Ct);
        Assert.NotNull(await access.GetAsync(id, viewer, Ct));
        Assert.Null(await access.GetAsync(id, viewer with { SecurityStamp = "stale" }, Ct));
        foreach (var path in paths)
        {
            using var response = await client.GetAsync(new Uri($"/jobs/{id}/{path}", UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        history = await client.GetStringAsync(new Uri("/inbox/history", UriKind.Relative), Ct);
        Assert.Contains(id, history, StringComparison.Ordinal);
        Assert.Contains("synthetic-private-upload.pdf", history, StringComparison.Ordinal);

        var secondId = Guid.NewGuid();
        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            var second = new Document
            {
                Id = secondId,
                OwnerId = 43,
                Source = "synthetic",
                SourceItemId = "second",
                Title = "Synthetic second document",
            };
            second.Jobs.Add(new DocumentJob { JobId = id });
            db.Documents.Add(second);
            await db.SaveChangesAsync(Ct);
        }
        Assert.Null(await access.GetAsync(id, viewer, Ct));
        Assert.NotNull(await access.GetAsync(id, owner, Ct));
        await using (var db = await databases.CreateDbContextAsync(Ct))
            await db.Documents.Where(d => d.Id == secondId).ExecuteDeleteAsync(Ct);

        await using (var db = await databases.CreateDbContextAsync(Ct))
            await db.Documents.Where(d => d.Id == documentId)
                .ExecuteUpdateAsync(set => set.SetProperty(d => d.TrashedAt, now), Ct);
        Assert.Null(await access.GetAsync(id, owner, Ct));
        foreach (var path in paths)
        {
            using var response = await client.GetAsync(new Uri($"/jobs/{id}/{path}", UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        history = await client.GetStringAsync(new Uri("/inbox/history", UriKind.Relative), Ct);
        Assert.DoesNotContain(id, history, StringComparison.Ordinal);

        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            db.DeletedDocumentSources.Add(new DeletedDocumentSource { Source = "scan", SourceItemId = id, SourcePart = 1, DeletedAt = now });
            await db.Documents.Where(d => d.Id == documentId).ExecuteDeleteAsync(Ct);
            await db.SaveChangesAsync(Ct);
        }
        Assert.Null(await access.GetAsync(id, owner, Ct));
        foreach (var path in paths)
        {
            using var response = await client.GetAsync(new Uri($"/jobs/{id}/{path}", UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("pages/1")]
    [InlineData("thumbnails/1")]
    [InlineData("enhanced/1")]
    [InlineData("document.pdf")]
    public async Task Opened_job_file_finishes_without_blocking_a_visibility_change(string path)
    {
        await using var app = new KennyWebFactory(Settings);
        var id = await SeedJobAsync(app, JobState.Review);
        var folders = app.Services.GetRequiredService<JobFolders>();
        using var image = new MagickImage(MagickColors.White, 4, 4);
        var jpeg = image.ToByteArray(MagickFormat.Jpeg);
        await folders.WritePageAsync(id, 1, jpeg, "image/jpeg", Ct);
        await folders.WriteAsync(id, JobFolders.EnhancedPage(1), jpeg, Ct);
        await folders.WriteAsync(id, JobFolders.DocumentPdf, [1, 2, 3], Ct);
        var documentId = Guid.NewGuid();
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await using (var setup = await databases.CreateDbContextAsync(Ct))
        {
            setup.Accounts.Add(new Account
            {
                Id = 43,
                Username = "other",
                NormalizedUsername = "OTHER",
                DisplayName = "Other",
                SecurityStamp = "other",
            });
            setup.Documents.Add(new Document
            {
                Id = documentId,
                OwnerId = 43,
                Source = "scan",
                SourceItemId = id,
                HouseholdVisible = true,
                Title = "Synthetic document",
            });
            await setup.SaveChangesAsync(Ct);
        }

        using var body = new PausedResponse();
        var response = app.Server.SendAsync(context =>
        {
            context.Request.Method = "GET";
            context.Request.Path = $"/jobs/{id}/{path}";
            context.Response.Body = body;
        }, Ct);
        try
        {
            await body.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            await using var db = await databases.CreateDbContextAsync(Ct);
            await db.Documents.Where(document => document.Id == documentId)
                .ExecuteUpdateAsync(set => set.SetProperty(document => document.HouseholdVisible, false), Ct)
                .WaitAsync(TimeSpan.FromSeconds(15), Ct);
            using var client = app.CreateClient();
            using var denied = await client.GetAsync(new Uri($"/jobs/{id}/{path}", UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        }
        finally
        {
            body.Resume.TrySetResult();
        }

        Assert.Equal(200, (await response.WaitAsync(TimeSpan.FromSeconds(15), Ct)).Response.StatusCode);
        Assert.NotEmpty(body.ToArray());
    }

    [Theory]
    [InlineData("pages/1")]
    [InlineData("thumbnails/1")]
    [InlineData("enhanced/1")]
    [InlineData("document.pdf")]
    public async Task Job_file_waits_for_pending_revocation_before_opening(string path)
    {
        await using var app = new KennyWebFactory(Settings);
        var id = await SeedJobAsync(app, JobState.Review);
        var folders = app.Services.GetRequiredService<JobFolders>();
        using var image = new MagickImage(MagickColors.White, 4, 4);
        var jpeg = image.ToByteArray(MagickFormat.Jpeg);
        await folders.WritePageAsync(id, 1, jpeg, "image/jpeg", Ct);
        await folders.WriteAsync(id, JobFolders.EnhancedPage(1), jpeg, Ct);
        await folders.WriteAsync(id, JobFolders.DocumentPdf, [1, 2, 3], Ct);
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        var documentId = Guid.NewGuid();
        await using (var setup = await databases.CreateDbContextAsync(Ct))
        {
            setup.Accounts.Add(new Account
            {
                Id = 43,
                Username = "other",
                NormalizedUsername = "OTHER",
                DisplayName = "Other",
                SecurityStamp = "other",
            });
            setup.Documents.Add(new Document
            {
                Id = documentId,
                OwnerId = 43,
                Source = "scan",
                SourceItemId = id,
                HouseholdVisible = true,
                Title = "Synthetic document",
            });
            await setup.SaveChangesAsync(Ct);
        }
        await using var db = await databases.CreateDbContextAsync(Ct);
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        await db.Documents.Where(document => document.Id == documentId)
            .ExecuteUpdateAsync(set => set.SetProperty(document => document.HouseholdVisible, false), Ct);
        using var client = app.CreateClient();
        var response = client.GetAsync(new Uri($"/jobs/{id}/{path}", UriKind.Relative), Ct);
        await using var observer = await databases.CreateDbContextAsync(Ct);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!await observer.Database.SqlQueryRaw<bool>("""
            SELECT EXISTS (
                SELECT 1 FROM pg_stat_activity
                WHERE datname = current_database() AND wait_event_type = 'Lock'
                    AND query LIKE '%FOR SHARE%'
            ) AS "Value"
            """).SingleAsync(Ct))
        {
            Assert.False(response.IsCompleted, "The file was delivered before the pending revocation.");
            Assert.True(DateTime.UtcNow < deadline, "The file request did not wait for the pending revocation.");
            await Task.Delay(20, Ct);
        }
        await transaction.CommitAsync(Ct);
        using var denied = await response.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
    }

    [Fact]
    public async Task Concurrent_job_reads_share_locks_and_cancelled_reads_release_them()
    {
        await using var app = new KennyWebFactory(Settings);
        var id = await SeedJobAsync(app, JobState.Review);
        var access = app.Services.GetRequiredService<JobAccess>();
        var caller = new SignedInUser(42, TestUser.Username, "Test User", true, "test");
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var first = access.ReadWhileVisibleAsync(id, caller, async () =>
        {
            firstEntered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellation.Token);
        }, cancellation.Token);
        var second = access.ReadWhileVisibleAsync(id, caller, async () =>
        {
            secondEntered.TrySetResult();
            await resume.Task.WaitAsync(Ct);
        }, Ct);
        try
        {
            await Task.WhenAll(firstEntered.Task, secondEntered.Task).WaitAsync(TimeSpan.FromSeconds(15), Ct);
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        }
        finally
        {
            resume.TrySetResult();
        }
        Assert.True(await second.WaitAsync(TimeSpan.FromSeconds(15), Ct));

        await using var db = await app.Services.GetRequiredService<IDbContextFactory<KennyDb>>().CreateDbContextAsync(Ct);
        Assert.Equal(1, await db.Jobs.Where(job => job.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(job => job.HasDeletedDocument, true), Ct)
            .WaitAsync(TimeSpan.FromSeconds(15), Ct));
        Assert.False(await access.ReadWhileVisibleAsync(id, caller, () => Task.CompletedTask, Ct));
    }

    [Fact]
    public async Task Aborted_job_file_response_does_not_hold_access_locks()
    {
        await using var app = new KennyWebFactory(Settings);
        var id = await SeedJobAsync(app, JobState.Review);
        await app.Services.GetRequiredService<JobFolders>().WriteAsync(id, JobFolders.DocumentPdf, [1, 2, 3], Ct);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var body = new PausedResponse();
        var response = app.Server.SendAsync(context =>
        {
            context.Request.Method = "GET";
            context.Request.Path = $"/jobs/{id}/document.pdf";
            context.RequestAborted = cancellation.Token;
            context.Response.Body = body;
        }, cancellation.Token);
        try
        {
            await body.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => response.WaitAsync(TimeSpan.FromSeconds(15), Ct));
            Assert.Empty(body.ToArray());
        }
        finally
        {
            body.Resume.TrySetResult();
        }

        await using var db = await app.Services.GetRequiredService<IDbContextFactory<KennyDb>>().CreateDbContextAsync(Ct);
        Assert.Equal(1, await db.Jobs.Where(job => job.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(job => job.HasDeletedDocument, true), Ct)
            .WaitAsync(TimeSpan.FromSeconds(15), Ct));
    }

    [Fact]
    public async Task Open_job_and_history_refresh_when_the_owner_changes_visibility()
    {
        await using var app = new KennyWebFactory(Settings);
        var id = JobFolders.NewId();
        var documentId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        await app.Services.GetRequiredService<JobStore>().AddAsync(new Job
        {
            Id = id,
            User = "other",
            Scanner = "Synthetic scanner",
            Preset = "page-by-page",
            Source = JobSource.Pdf,
            OriginalFileName = "synthetic-private-upload.pdf",
            State = JobState.Done,
            DocumentId = documentId,
            Created = now,
            Updated = now,
        }, Ct);
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<KennyDb>>().CreateDbContextAsync(Ct))
        {
            db.Accounts.Add(new Account
            {
                Id = 42,
                Username = TestUser.Username,
                NormalizedUsername = "TESTER",
                DisplayName = "Test User",
                SecurityStamp = "test",
            });
            db.Accounts.Add(new Account
            {
                Id = 43,
                Username = "other",
                NormalizedUsername = "OTHER",
                DisplayName = "Other",
                SecurityStamp = "other",
            });
            db.Documents.Add(new Document
            {
                Id = documentId,
                OwnerId = 43,
                Source = "scan",
                SourceItemId = id,
                HouseholdVisible = true,
                Title = "Synthetic document",
            });
            await db.SaveChangesAsync(Ct);
        }
        using var context = new BunitContext();
        var page = RenderReviewPage(context, app, id, interactive: true);
        var viewer = new SignedInUser(42, TestUser.Username, "Test User", true, "test");
        var authentication = Task.FromResult(new AuthenticationState(KennyClaims.Principal(viewer)));
        var history = context.Render<InboxPage>(p => p.Add(c => c.Section, "history").AddCascadingValue(authentication));
        page.WaitForAssertion(() => Assert.Contains("synthetic-private-upload.pdf", page.Markup, StringComparison.Ordinal));
        history.WaitForAssertion(() => Assert.Contains("synthetic-private-upload.pdf", history.Markup, StringComparison.Ordinal));

        var owner = new SignedInUser(43, "other", "Other", false, "other");
        var changed = await app.Services.GetRequiredService<DocumentVisibilityService>()
            .SetAsync(documentId, 1, false, owner, Ct);

        Assert.Equal(DocumentVisibilityStatus.Succeeded, changed.Status);
        page.WaitForAssertion(() => Assert.DoesNotContain("synthetic-private-upload.pdf", page.Markup, StringComparison.Ordinal));
        history.WaitForAssertion(() => Assert.DoesNotContain("synthetic-private-upload.pdf", history.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Open_review_and_inbox_refresh_when_the_account_is_disabled()
    {
        await using var app = new KennyWebFactory(Settings);
        var id = await SeedJobAsync(app, JobState.Review, new ReviewDraft { Title = "Synthetic title" });
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<KennyDb>>().CreateDbContextAsync(Ct))
        {
            db.Accounts.Add(new Account
            {
                Id = 43,
                Username = "admin",
                NormalizedUsername = "ADMIN",
                DisplayName = "Admin",
                IsAdmin = true,
                SecurityStamp = "admin",
            });
            await db.SaveChangesAsync(Ct);
        }
        using var context = new BunitContext();
        var page = RenderReviewPage(context, app, id, interactive: true);
        var caller = new SignedInUser(42, TestUser.Username, "Test User", true, "test");
        var authentication = Task.FromResult(new AuthenticationState(KennyClaims.Principal(caller)));
        var inbox = context.Render<InboxPage>(p => p.Add(c => c.Section, "ready").AddCascadingValue(authentication));
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#title")));
        inbox.WaitForAssertion(() => Assert.Contains(id, inbox.Markup, StringComparison.Ordinal));

        var result = await app.Services.GetRequiredService<AccountService>().SetDisabledAsync(42, true, 43, Ct);

        Assert.True(result.Succeeded);
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("#title")));
        inbox.WaitForAssertion(() => Assert.DoesNotContain(id, inbox.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Scan_button_starts_a_job_whose_page_is_served_as_an_image()
    {
        await using var scanner = new FakeScannerFactory();
        await using var app = new KennyWebFactory(Settings, scanner);
        await TestUser.EnsureAccountAsync(app, Ct);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var home = await client.GetStringAsync(new Uri("/home", UriKind.Relative), Ct);
        var token = AntiforgeryField().Match(home).Groups[1].Value;
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token),
            ["scanner"] = "Test scanner",
            ["preset"] = "page-by-page",
        });
        using var started = await client.PostAsync(new Uri("/jobs", UriKind.Relative), form, Ct);

        Assert.Equal(HttpStatusCode.Redirect, started.StatusCode);
        var jobPage = started.Headers.Location?.OriginalString ?? "";
        Assert.Matches("^/jobs/[0-9a-f]{32}$", jobPage);
        var job = await app.Services.GetRequiredService<JobStore>().GetAsync(jobPage["/jobs/".Length..], Ct);
        Assert.Equal(TestUser.Username, job?.User);

        using var image = await WaitForPageAsync(client, jobPage + "/pages/1");
        Assert.Equal("image/jpeg", image.Content.Headers.ContentType?.MediaType);
        Assert.Contains("no-store", image.Headers.CacheControl?.ToString() ?? "", StringComparison.Ordinal);
    }

    [Fact]
    [Extended("duplex page-by-page UI flow with several rendered pages; the other job-flow tests stay Essential")]
    public async Task Duplex_shows_saved_pages_and_a_repeat_action_and_remembers_the_selection()
    {
        await using var scanner = new FakeScannerFactory(new Dictionary<string, string?> { ["PageDelayMs"] = "60000", ["PagesInFeeder"] = "1" });
        await using var app = new KennyWebFactory(new Dictionary<string, string?>(Settings)
        {
            ["Kenny:Mistral:DailyLimitUsd"] = "0",
            ["Kenny:Presets:1:Resolution"] = "100",
        }, scanner, scanTimings: new ScanTimings
        {
            PagePollInitial = JobHarness.Fast.PagePollInitial,
            PagePollMax = JobHarness.Fast.PagePollMax,
        });
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await TestUser.EnsureAccountAsync(app, Ct);
        var home = await client.GetStringAsync(new Uri("/home", UriKind.Relative), Ct);
        Assert.Contains("Choose a scanner and preset", home, StringComparison.Ordinal);
        var path = await PostScanAsync(client, home);
        await scanner.ReleasePageAsync(Ct);

        var live = await WaitForMarkupAsync(client, path, "1 page saved so far.");
        Assert.Contains("Latest page", live, StringComparison.Ordinal);
        Assert.DoesNotContain("Scan next document", live, StringComparison.Ordinal);
        await scanner.ReleasePageAsync(Ct);

        var saved = await WaitForMarkupAsync(client, path, "Capture saved: 2 pages.");
        Assert.Contains("Scan next document", saved, StringComparison.Ordinal);
        Assert.Contains($"{path}/pages/2?v=", saved, StringComparison.Ordinal);
        Assert.Contains($"{path}/thumbnails/1?v=", saved, StringComparison.Ordinal);
        using var thumbnail = await client.GetAsync(new Uri(path + "/thumbnails/1", UriKind.Relative), Ct);
        thumbnail.EnsureSuccessStatusCode();
        Assert.True(thumbnail.Headers.CacheControl?.NoStore);
        using var image = new MagickImage(await thumbnail.Content.ReadAsByteArrayAsync(Ct));
        Assert.InRange(image.Width, 1u, 240u);
        Assert.InRange(image.Height, 1u, 320u);

        using var anotherBrowser = app.CreateClient();
        var remembered = await anotherBrowser.GetStringAsync(new Uri("/home", UriKind.Relative), Ct);
        var quickAction = remembered.IndexOf("Scan from feeder", StringComparison.Ordinal);
        var options = remembered.IndexOf("Scan options", StringComparison.Ordinal);
        Assert.True(quickAction >= 0 && options > quickAction);
        var store = app.Services.GetRequiredService<JobStore>();
        Assert.Equal(new CaptureSelection("Test scanner", "duplex"), await store.LastCaptureAsync(TestUser.Username, Ct));
        Assert.Null(await store.LastCaptureAsync("someone-else", Ct));
        Assert.NotEqual(path, await PostScanAsync(client, saved));
    }

    [Fact]
    public async Task Review_page_shows_the_draft_for_editing_without_asking_paperless()
    {
        await using var scanner = new FakeScannerFactory();
        await using var app = new KennyWebFactory(Settings, scanner);
        await TestUser.EnsureAccountAsync(app, Ct);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var id = JobFolders.NewId();
        var folders = app.Services.GetRequiredService<JobFolders>();
        folders.Create(id);
        await folders.WriteTextAsync(id, JobFolders.TesseractText, "Synthetischer Text", Ct);
        await folders.WriteTextAsync(id, JobFolders.AiReply,
            """{"titel":"Rechnung Musterfirma","datum":"2024-03-01","datumsbeleg":"vom 01.03.2024","korrespondent":"Musterfirma GmbH","partnerbeleg":"Musterfirma GmbH","typ":"Rechnung","typbeleg":"Rechnung","tags":[],"felder":[],"kurz":"Rechnung der Musterfirma.","unsicher":"","nicht_vorhanden":[],"entscheidung":""}""",
            Ct);
        await app.Services.GetRequiredService<JobStore>().AddAsync(new Job
        {
            Id = id,
            User = "tester",
            Scanner = "Test scanner",
            Preset = "page-by-page",
            State = JobState.Review,
            Pages = 1,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        }, Ct);
        await app.Services.GetRequiredService<ReviewDrafts>().SaveAsync(
            id,
            new ReviewDraft { Title = "Rechnung Stuhl", Date = "01.03.2024", Tags = { "Versicherung" } },
            Ct);

        var html = await client.GetStringAsync(new Uri($"/jobs/{id}", UriKind.Relative), Ct);

        Assert.Contains("value=\"Rechnung Stuhl\"", html, StringComparison.Ordinal);
        Assert.Contains("Versicherung", html, StringComparison.Ordinal);
        Assert.Contains(">Accept</button>", html, StringComparison.Ordinal);
        Assert.Contains("✓ Saved.", html, StringComparison.Ordinal);
        Assert.Contains("aria-invalid=\"true\"", html, StringComparison.Ordinal);
        Assert.Contains("href=\"#date\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"date-error\"", html, StringComparison.Ordinal);
        Assert.Contains("Checks held back:", html, StringComparison.Ordinal);
        Assert.Contains("2024-03-01", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Held back by the checks", html, StringComparison.Ordinal);
        // The review no longer reads Paperless's catalog (decision 24), so a missing token is not its concern.
        Assert.DoesNotContain("No Paperless API token", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Review_shows_its_place_in_the_queue_with_keyboard_accept_and_next_skip_and_recovery()
    {
        await using var scanner = new FakeScannerFactory();
        await using var app = new KennyWebFactory(Settings, scanner);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var first = await SeedJobAsync(app, JobState.Review, new ReviewDraft { Title = "Erste", Date = "2024-03-01" });
        var second = await SeedJobAsync(app, JobState.Review, new ReviewDraft { Title = "Zweite", Date = "2024-03-02" });
        await SeedJobAsync(app, JobState.Failed);

        var html = await client.GetStringAsync(new Uri($"/jobs/{first}", UriKind.Relative), Ct);

        Assert.Contains("aria-label=\"Review queue\"", html, StringComparison.Ordinal);
        Assert.Contains("Review 1 of 2", html, StringComparison.Ordinal);
        Assert.Contains(">Accept &amp; next</button>", html, StringComparison.Ordinal);
        // Blazor encodes the plus sign in attributes.
        var decoded = WebUtility.HtmlDecode(html);
        Assert.Contains("aria-keyshortcuts=\"Control+Enter\"", decoded, StringComparison.Ordinal);
        Assert.Contains("aria-keyshortcuts=\"Alt+N\"", decoded, StringComparison.Ordinal);
        Assert.Contains("Skip", html, StringComparison.Ordinal);
        Assert.Contains("1 job needs recovery", html, StringComparison.Ordinal);
        Assert.Contains("href=\"inbox/needs-you\"", html, StringComparison.Ordinal);
        // Opening a review never accepts it or the one after it.
        var store = app.Services.GetRequiredService<JobStore>();
        Assert.Equal(JobState.Review, (await store.GetAsync(first, Ct))?.State);
        Assert.Equal(JobState.Review, (await store.GetAsync(second, Ct))?.State);
    }

    [Fact]
    public async Task Accepted_job_offers_the_next_waiting_review()
    {
        await using var scanner = new FakeScannerFactory();
        await using var app = new KennyWebFactory(Settings, scanner);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var done = await SeedJobAsync(app, JobState.Done);
        var waiting = await SeedJobAsync(app, JobState.Review, new ReviewDraft { Title = "Wartet", Date = "2024-03-01" });
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            db.Documents.Add(new Document
            {
                OwnerId = 42,
                Source = "scan",
                SourceItemId = done,
                Title = "Synthetic document",
            });
            await db.SaveChangesAsync(Ct);
        }

        var html = await client.GetStringAsync(new Uri($"/jobs/{done}", UriKind.Relative), Ct);

        Assert.Contains("1 ready for review", html, StringComparison.Ordinal);
        Assert.Contains($"href=\"jobs/{waiting}\"", html, StringComparison.Ordinal);
        Assert.Contains("Review next", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "kenny-sleep")]
    [InlineData(ProcessingStep.Waiting, "kenny-sleep")]
    [InlineData(ProcessingStep.Enhancing, "kenny-128")]
    [InlineData(ProcessingStep.MistralOcr, "kenny-ai")]
    [InlineData(ProcessingStep.Analysing, "kenny-ai")]
    public async Task Processing_job_shows_kenny_doing_the_current_step(ProcessingStep? step, string drawing)
    {
        await using var app = new KennyWebFactory(Settings);
        using var client = app.CreateClient();
        var id = await SeedJobAsync(app, JobState.Processing);
        await app.Services.GetRequiredService<JobStore>().UpdateAsync(id, job => job.Step = step, Ct);

        var html = await client.GetStringAsync(new Uri($"/jobs/{id}", UriKind.Relative), Ct);

        var document = await new HtmlParser().ParseDocumentAsync(html, Ct);
        Assert.Contains(drawing == "kenny-sleep" ? "Kenny is napping" : "Kenny is on it", document.Body?.TextContent, StringComparison.Ordinal);
        var source = Assert.Single(document.QuerySelectorAll("main .card img")).GetAttribute("src");
        Assert.StartsWith($"img/{drawing}.", source, StringComparison.Ordinal);
        using var image = await client.GetAsync(new Uri("/" + source, UriKind.Relative), Ct);
        Assert.Equal("image/webp", image.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Processing_job_shows_detailed_ai_retry_progress()
    {
        await using var app = new KennyWebFactory(Settings);
        using var client = app.CreateClient();
        var id = await SeedJobAsync(app, JobState.Processing);
        await app.Services.GetRequiredService<JobStore>().UpdateAsync(
            id,
            job => job.Step = ProcessingStep.Analysing,
            Ct);
        app.Services.GetRequiredService<JobAiProgressStore>().Report(id, new JobAiProgress(
            JobAiProgress.TaskKind.Metadata,
            JobAiProgress.StageKind.Retrying,
            2,
            3,
            JobAiProgress.RetryReasonKind.RateLimited,
            RetryDelay: TimeSpan.FromSeconds(2)));

        var html = await client.GetStringAsync(new Uri($"/jobs/{id}", UriKind.Relative), Ct);
        var progress = (await new HtmlParser().ParseDocumentAsync(html, Ct)).QuerySelector("[data-ai-progress]");

        Assert.NotNull(progress);
        Assert.Contains("The AI service is limiting requests.", progress.TextContent, StringComparison.Ordinal);
        Assert.Contains("attempt 2 of 3 in 2 seconds", progress.TextContent, StringComparison.Ordinal);
    }

    static async Task<string> SeedJobAsync(KennyWebFactory app, JobState state, ReviewDraft? draft = null)
    {
        await TestUser.EnsureAccountAsync(app, Ct);
        var id = JobFolders.NewId();
        app.Services.GetRequiredService<JobFolders>().Create(id);
        await app.Services.GetRequiredService<JobStore>().AddAsync(new Job
        {
            Id = id,
            User = "tester",
            Scanner = "Test scanner",
            Preset = "page-by-page",
            State = state,
            Pages = 1,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        }, Ct);
        if (draft is not null)
            await app.Services.GetRequiredService<ReviewDrafts>().SaveAsync(id, draft, Ct);
        return id;
    }

    [Fact]
    public async Task Review_shows_the_document_with_its_pages_and_texts_beside_the_form()
    {
        await using var scanner = new FakeScannerFactory();
        await using var app = new KennyWebFactory(Settings, scanner);
        await TestUser.EnsureAccountAsync(app, Ct);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var id = JobFolders.NewId();
        var folders = app.Services.GetRequiredService<JobFolders>();
        folders.Create(id);
        await folders.WriteTextAsync(id, JobFolders.PagesJson,
            """[{"Number":1,"SkewAngle":0,"Deskewed":false,"DarkShare":0.04,"Blank":false},{"Number":2,"SkewAngle":1.5,"Deskewed":true,"DarkShare":0.03,"Blank":false}]""", Ct);
        await folders.WritePageAsync(id, 1, [1], "image/jpeg", Ct);
        await folders.WritePageAsync(id, 2, [2], "image/jpeg", Ct);
        await folders.WriteTextAsync(id, JobFolders.TesseractText, "Synthetischer Text", Ct);
        await app.Services.GetRequiredService<JobStore>().AddAsync(new Job
        {
            Id = id,
            User = "tester",
            Scanner = "Test scanner",
            Preset = "page-by-page",
            State = JobState.Review,
            Pages = 2,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        }, Ct);

        var html = await client.GetStringAsync(new Uri($"/jobs/{id}", UriKind.Relative), Ct);

        Assert.Contains("aria-label=\"Document\"", html, StringComparison.Ordinal);
        Assert.Contains("Page 1 of 2", html, StringComparison.Ordinal);
        Assert.Contains($"jobs/{id}/enhanced/2", html, StringComparison.Ordinal);
        Assert.Contains(">Tesseract text", html, StringComparison.Ordinal);
        // Without Mistral's text or an AI proposal, their tabs are left out rather than shown empty.
        Assert.DoesNotContain(">Mistral text", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">AI checks", html, StringComparison.Ordinal);
        Assert.Contains(">Accept</button>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Job_start_without_antiforgery_token_is_refused()
    {
        await using var scanner = new FakeScannerFactory();
        await using var app = new KennyWebFactory(Settings, scanner);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["scanner"] = "Test scanner", ["preset"] = "page-by-page" });

        using var response = await client.PostAsync(new Uri("/jobs", UriKind.Relative), form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_scanner_returns_to_the_home_page_with_the_problem()
    {
        await using var scanner = new FakeScannerFactory();
        await using var app = new KennyWebFactory(Settings, scanner);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var home = await client.GetStringAsync(new Uri("/home", UriKind.Relative), Ct);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(AntiforgeryField().Match(home).Groups[1].Value),
            ["scanner"] = "Gone scanner",
            ["preset"] = "page-by-page",
        });

        using var response = await client.PostAsync(new Uri("/jobs", UriKind.Relative), form, Ct);

        Assert.Equal("/home?problem=UnknownScanner", response.Headers.Location?.OriginalString);
        var html = await client.GetStringAsync(response.Headers.Location, Ct);
        Assert.Contains("This scanner is no longer configured.", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/jobs/not-a-job/pages/1")]
    [InlineData("/jobs/0123456789abcdef0123456789abcdef/pages/1")]
    [InlineData("/jobs/0123456789abcdef0123456789abcdef/enhanced/1")]
    [InlineData("/jobs/0123456789abcdef0123456789abcdef/thumbnails/1")]
    [InlineData("/jobs/0123456789abcdef0123456789abcdef/document.pdf")]
    [InlineData("/jobs/..%2F..%2Fetc/document.pdf")]
    public async Task Page_image_of_an_unknown_job_is_not_found(string path)
    {
        await using var app = new KennyWebFactory(Settings);
        using var client = app.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    sealed class PausedResponse : MemoryStream
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult();
            await Resume.Task.WaitAsync(cancellationToken);
            await base.WriteAsync(buffer, cancellationToken);
        }

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            await Resume.Task.WaitAsync(cancellationToken);
            await base.WriteAsync(buffer.AsMemory(offset, count), cancellationToken);
        }
    }

    static async Task<HttpResponseMessage> WaitForPageAsync(HttpClient client, string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
            if (response.StatusCode == HttpStatusCode.OK || DateTime.UtcNow > deadline)
                return response;
            response.Dispose();
            await Task.Delay(50, Ct);
        }
    }

    static async Task<string> PostScanAsync(HttpClient client, string html)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(AntiforgeryField().Match(html).Groups[1].Value),
            ["scanner"] = "Test scanner",
            ["preset"] = "duplex",
        });
        using var response = await client.PostAsync(new Uri("/jobs", UriKind.Relative), form, Ct);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var path = response.Headers.Location?.OriginalString ?? "";
        Assert.Matches("^/jobs/[0-9a-f]{32}$", path);
        return path;
    }

    static async Task<string> WaitForMarkupAsync(HttpClient client, string path, string text)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        string html;
        do
        {
            html = await client.GetStringAsync(new Uri(path, UriKind.Relative), Ct);
            if (html.Contains(text, StringComparison.Ordinal))
                return html;
            await Task.Delay(50, Ct);
        } while (DateTime.UtcNow < deadline);
        Assert.Contains(text, html, StringComparison.Ordinal);
        return html;
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryField();
}
