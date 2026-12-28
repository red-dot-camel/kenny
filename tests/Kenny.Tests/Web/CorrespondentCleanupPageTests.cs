using Bunit;
using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Tests.Data;
using Kenny.Web;
using Kenny.Web.Access;
using Kenny.Web.Components.Pages;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Web;

public sealed class CorrespondentCleanupPageTests
{
    [Fact]
    public async Task A_merge_that_leaves_out_an_identity_with_the_same_name_offers_to_add_it()
    {
        var ct = Xunit.TestContext.Current.CancellationToken;
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var app = new KennyWebFactory(database.Settings.ToDictionary(pair => pair.Key, pair => (string?)pair.Value));
        var caller = new SignedInUser(42, TestUser.Username, "Test User", true, "test");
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
            db.AddRange(
                new Correspondent { Name = "AGS Test GmbH" },
                new Correspondent { Name = "AGS-Test GmbH" },
                new Correspondent { Name = "AGS Test GmbH." });
            await db.SaveChangesAsync(ct);
        }

        using var context = new BunitContext();
        context.Services.AddKennyLocalization();
        context.Services.AddSingleton(app.Services.GetRequiredService<CorrespondentDuplicateService>());
        context.Services.AddSingleton(app.Services.GetRequiredService<CorrespondentConsolidationService>());
        var authentication = Task.FromResult(new AuthenticationState(KennyClaims.Principal(caller)));
        var page = context.Render<CorrespondentCleanupPage>(p => p.AddCascadingValue(authentication));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#correspondent-cleanup-search")));
        AngleSharp.Dom.IElement Manual() =>
            page.FindAll("section").First(section => section.QuerySelector("#correspondent-cleanup-search") is not null);
        AngleSharp.Dom.IElement Box(int index) => Manual().QuerySelectorAll("li input[type=checkbox]")[index];

        Assert.Equal(3, Manual().QuerySelectorAll("li input[type=checkbox]").Length);
        // The page preselects a suggested pair on load; end up with exactly the first two identities selected.
        for (var index = 0; index < 3; index++)
        {
            if (Box(index).HasAttribute("checked") != index < 2)
            {
                var current = index;
                await page.InvokeAsync(() => Box(current).Change(true));
            }
        }
        page.WaitForAssertion(() => Assert.Equal(2, Manual().QuerySelectorAll("input[name=canonical]").Length));
        await page.InvokeAsync(() => Manual().QuerySelector("button.btn-primary")!.Click());

        page.WaitForAssertion(() => Assert.Contains("already uses this name", page.Find("[role=alert]").TextContent, StringComparison.Ordinal));
        var add = Assert.Single(page.FindAll("[role=alert] button"));
        Assert.StartsWith("Add to selection:", add.TextContent.Trim(), StringComparison.Ordinal);
        await page.InvokeAsync(() => add.Click());
        page.WaitForAssertion(() => Assert.Equal(3, Manual().QuerySelectorAll("input[name=canonical]").Length));
        await page.InvokeAsync(() => Manual().QuerySelector("button.btn-primary")!.Click());

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[role=status].alert")));
        await using var verify = await factory.CreateDbContextAsync(ct);
        Assert.Single(await verify.Set<Correspondent>().Where(c => c.MergedIntoId == null).ToListAsync(ct));
    }
}
