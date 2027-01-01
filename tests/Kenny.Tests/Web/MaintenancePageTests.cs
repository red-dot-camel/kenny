using Bunit;
using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Maintenance;
using Kenny.Tests.Data;
using Kenny.Web;
using Kenny.Web.Access;
using Kenny.Web.Components.Pages;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Web;

public sealed class MaintenancePageTests
{
    [Fact]
    public async Task An_admin_can_skip_unavailable_suggestions_and_check_archive_integrity()
    {
        var ct = Xunit.TestContext.Current.CancellationToken;
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var app = new KennyWebFactory(database.Settings.ToDictionary(pair => pair.Key, pair => (string?)pair.Value));
        var caller = new SignedInUser(42, TestUser.Username, "Test User", true, "test");
        var document = new Document
        {
            OwnerId = caller.Id,
            Source = "synthetic-web",
            SourceItemId = "maintenance-trashed",
            Title = "Synthetic document",
            TrashedAt = DateTimeOffset.UtcNow,
        };
        var session = new MaintenanceSession
        {
            OwnerId = caller.Id,
            State = MaintenanceSessionState.Active,
            VisibleDocumentCount = 1,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        };
        session.Items.Add(new MaintenanceSessionItem
        {
            SuggestionId = "synthetic-item",
            Kind = MaintenanceSuggestionKind.PoorOcr,
            Impact = MaintenanceImpact.Low,
            State = MaintenanceSessionItemState.Pending,
            Rank = 1,
            DocumentIds = [document.Id],
            EvidenceJson = "[]",
        });
        var factory = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await using (var db = await factory.CreateDbContextAsync(ct))
        {
            db.Accounts.Add(new Account
            {
                Id = caller.Id,
                Username = TestUser.Username,
                NormalizedUsername = "TESTER",
                DisplayName = "Test User",
                IsAdmin = true,
                SecurityStamp = "test",
            });
            db.Documents.Add(document);
            db.MaintenanceSessions.Add(session);
            await db.SaveChangesAsync(ct);
        }

        using var context = new BunitContext();
        context.Services.AddKennyLocalization();
        var sessions = app.Services.GetRequiredService<MaintenanceSessionService>();
        context.Services.AddSingleton(sessions);
        context.Services.AddSingleton(app.Services.GetRequiredService<ArchiveIntegrityCheck>());
        context.Services.AddSingleton(app.Services.GetRequiredService<CorrespondentResolutionService>());
        context.Services.AddSingleton(app.Services.GetRequiredService<CorrespondentConsolidationService>());
        var authentication = Task.FromResult(new AuthenticationState(KennyClaims.Principal(caller)));
        var page = context.Render<MaintenancePage>(p => p.AddCascadingValue(authentication));
        const string unavailable = "Some saved suggestions include documents that are no longer available. Their details and scope are hidden.";
        page.WaitForAssertion(() => Assert.Contains(unavailable, page.Find("[data-unavailable-maintenance]").TextContent));
        Assert.DoesNotContain(document.Id.ToString(), page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain(document.Title, page.Markup, StringComparison.Ordinal);

        var notice = page.Find("[data-unavailable-maintenance]");
        var skip = Assert.Single(notice.QuerySelectorAll("button"));
        Assert.Equal("Skip unavailable suggestions", skip.TextContent.Trim());
        await skip.ClickAsync();

        Assert.Contains("Session complete", page.Find("[data-unavailable-maintenance]").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain(page.FindAll("[data-unavailable-maintenance] button"),
            button => button.TextContent.Trim() == "Skip unavailable suggestions");
        var saved = Assert.IsType<MaintenanceSessionSnapshot>(await sessions.GetAsync(session.Id, caller, ct));
        Assert.Equal(MaintenanceSessionState.Completed, saved.State);
        Assert.True(saved.HasUnavailableItems);
        Assert.False(saved.HasSkippableUnavailableItems);
        Assert.Empty(saved.Items);
        await using var savedDb = await factory.CreateDbContextAsync(ct);
        var savedItem = await savedDb.Set<MaintenanceSessionItem>().SingleAsync(item => item.SessionId == session.Id, ct);
        Assert.Equal(MaintenanceSessionDecision.Skip, savedItem.Decision);

        var integrity = page.Find("[data-archive-integrity]");
        var runCheck = integrity.QuerySelector("button");
        Assert.NotNull(runCheck);
        await runCheck.ClickAsync();
        page.WaitForAssertion(() =>
            Assert.Contains("The archive integrity check found no issues.", integrity.TextContent));
    }
}
