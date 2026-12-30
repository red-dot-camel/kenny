using System.Net;
using AngleSharp.Html.Parser;
using Kenny.Core.Access;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Research;
using Kenny.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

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
