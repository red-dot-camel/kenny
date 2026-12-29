using Bunit;
using Kenny.Core.Access;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Research;
using Kenny.Web;
using Kenny.Web.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pgvector;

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
    public async Task Ask_page_updates_indexing_progress_while_open()
    {
        await using var app = new KennyWebFactory(Settings);
        var databases = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await using var db = await databases.CreateDbContextAsync(Ct);
        db.Accounts.Add(new Account
        {
            Id = 42,
            Username = TestUser.Username,
            NormalizedUsername = "TESTER",
            DisplayName = "Test User",
            SecurityStamp = "test",
        });
        var first = new Document { OwnerId = 42, Source = "synthetic", SourceItemId = "first", Title = "First" };
        var second = new Document { OwnerId = 42, Source = "synthetic", SourceItemId = "second", Title = "Second" };
        db.Documents.AddRange(first, second);
        await db.SaveChangesAsync(Ct);

        var index = app.Services.GetRequiredService<DocumentEmbeddingIndex>();
        await using var context = new BunitContext();
        context.Services.AddKennyLocalization();
        context.Services.AddSingleton(index);
        context.Services.AddSingleton(app.Services.GetRequiredService<AskKenny>());
        context.Services.AddSingleton(app.Services.GetRequiredService<IOptions<KennyOptions>>());
        context.Services.AddSingleton<TimeProvider>(new FastTime());
        context.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        var page = context.Render<AskPage>();
        page.WaitForAssertion(() => Assert.Contains("read 0 of 2 documents", page.Markup, StringComparison.Ordinal));

        async Task MarkIndexedAsync(Document document)
        {
            db.DocumentEmbeddings.Add(new DocumentEmbedding
            {
                DocumentId = document.Id,
                SourceId = "metadata",
                Model = "mistral-embed",
                DocumentRevision = document.Revision,
                Vector = new Vector(new float[1024]),
                IndexedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
        }

        await MarkIndexedAsync(first);
        page.WaitForAssertion(() => Assert.Contains("read 1 of 2 documents", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        await MarkIndexedAsync(second);
        page.WaitForAssertion(() => Assert.DoesNotContain("documents so far", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        db.Documents.Add(new Document { OwnerId = 42, Source = "synthetic", SourceItemId = "third", Title = "Third" });
        await db.SaveChangesAsync(Ct);
        page.WaitForAssertion(() => Assert.Contains("read 2 of 3 documents", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
    }

    sealed class FastTime : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            TimeProvider.System.CreateTimer(callback, state, TimeSpan.FromMilliseconds(100), period);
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
        Assert.Contains("Ask Kenny", research, StringComparison.Ordinal);
        Assert.Contains("1 selected documents", ask, StringComparison.Ordinal);
        Assert.Contains("Follow-up questions keep this same scope", ask, StringComparison.Ordinal);
        Assert.Contains("Back to results", ask, StringComparison.Ordinal);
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
