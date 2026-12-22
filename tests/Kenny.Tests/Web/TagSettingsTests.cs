using Bunit;
using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Jobs;
using Kenny.Core.Rules;
using Kenny.Core.Tags;
using Kenny.Web.Access;
using Kenny.Web.Components.Pages.Settings;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Web;

public sealed class TagSettingsTests
{
    static CancellationToken Ct => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_page_saves_a_tag_with_a_subject_and_lists_it_with_its_mode()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>());
        var store = app.Services.GetRequiredService<TagStore>();
        using var context = Context(store);
        var page = context.Render<TagsSettingsPage>();
        page.WaitForAssertion(() => Assert.Contains("Versicherung", page.Find("ul.divide-y").TextContent, StringComparison.Ordinal));

        page.Find("#tag-name").Change("Familie Muster");
        page.Find("#tag-rule").Change("Alles, was Familie Muster betrifft.");
        Button(page, "Add a person or thing").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#tag-subject-name-0")));
        page.Find("#tag-subject-name-0").Change("Erika Muster");
        page.Find("#tag-subject-terms-0").Change("E. Muster\nMusterweg 5");
        page.Find("#tag-reach").Change(TagReach.Mentioned.ToString());
        page.Find("#tag-mode").Change(TagMode.Suggest.ToString());
        await page.Find("form").SubmitAsync();

        var definition = Assert.Single(await store.ListAsync(Ct), tag => tag.Definition.Name == "Familie Muster").Definition;
        Assert.Equal((TagMode.Suggest, TagReach.Mentioned), (definition.Mode, definition.Reach));
        Assert.Equal(["E. Muster", "Musterweg 5"], Assert.Single(definition.Subjects).Terms);
        Assert.Contains("Tag saved.", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Edit Familie Muster", page.Find("#tag-form").TextContent, StringComparison.Ordinal);
        var listed = page.FindAll("ul.divide-y button").Single(b => b.TextContent.Contains("Familie Muster", StringComparison.Ordinal));
        Assert.Contains("Suggest", listed.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_status_tag_cannot_leave_manual_and_an_unused_tag_is_removed_after_confirmation()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>());
        var store = app.Services.GetRequiredService<TagStore>();
        using var context = Context(store);
        var page = context.Render<TagsSettingsPage>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("ul.divide-y button")));

        page.Find("#tag-name").Change("Bezahlt");
        page.WaitForAssertion(() =>
        {
            Assert.True(page.Find("#tag-mode").HasAttribute("disabled"));
            Assert.Equal(TagMode.Manual.ToString(), page.Find("#tag-mode").GetAttribute("value"));
        });

        page.FindAll("ul.divide-y button").Single(b => b.TextContent.Contains("Fahrzeug", StringComparison.Ordinal)).Click();
        page.Find("#tag-remove").Click();
        Assert.Contains(await store.ListAsync(Ct), tag => tag.Definition.Name == "Fahrzeug");
        await page.Find("#tag-remove-confirm").ClickAsync(new());

        Assert.DoesNotContain(await store.ListAsync(Ct), tag => tag.Definition.Name == "Fahrzeug");
        Assert.Contains("Tag removed.", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_tag_page_shows_visible_outcomes_and_marks_a_demoted_tag()
    {
        await using var app = new KennyWebFactory(new Dictionary<string, string?>());
        var store = app.Services.GetRequiredService<TagStore>();
        var caller = (await app.Services.GetRequiredService<AccountService>()
            .CreateAsync("track-user", "Track User", "synthetic-password-1", false, null, Ct)).Account;
        Assert.NotNull(caller);
        var database = app.Services.GetRequiredService<IDbContextFactory<KennyDb>>();
        await using (var db = await database.CreateDbContextAsync(Ct))
        {
            var tag = db.Set<DocumentTag>().Single(stored => stored.Name == "Versicherung");
            var reviewedAt = TimeProvider.System.GetUtcNow();
            for (var i = 0; i < TagPerformanceService.MinimumPrefillProposals; i++)
            {
                var id = Guid.CreateVersion7().ToString("N");
                db.Jobs.Add(new Job
                {
                    Id = id,
                    User = caller.Username,
                    Scanner = "synthetic",
                    Preset = "synthetic",
                    State = JobState.Done,
                    Created = reviewedAt,
                    Updated = reviewedAt,
                });
                var document = new Document
                {
                    OwnerId = caller.Id,
                    Source = "scan",
                    SourceItemId = id,
                    SourcePart = 1,
                    Title = $"Synthetic review {i}",
                    FiledAt = reviewedAt,
                    ReviewedAt = reviewedAt,
                };
                document.Jobs.Add(new DocumentJob { JobId = id });
                if (i < 3)
                    document.Tags.Add(tag);
                document.ReviewEvidence.Add(new DocumentReviewEvidence
                {
                    Target = TargetKind.Tag,
                    TargetName = tag.Name,
                    Value = tag.Name,
                    Quote = "Synthetic quotation",
                    EvidenceGrade = EvidenceGrade.Verbatim,
                    Grade = ValueGrade.Review,
                });
                db.Documents.Add(document);
            }
            await db.SaveChangesAsync(Ct);
        }

        using var context = new BunitContext();
        context.Services.AddKennyLocalization();
        context.Services.AddSingleton(store);
        context.AddAuthorization().SetAuthorized(caller.Username);
        var authentication = Task.FromResult(new AuthenticationState(KennyClaims.Principal(caller)));
        var page = context.Render<TagsSettingsPage>(parameters => parameters.AddCascadingValue(authentication));
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("ul.divide-y button")));
        page.FindAll("ul.divide-y button").Single(button =>
            button.TextContent.Contains("Versicherung", StringComparison.Ordinal)).Click();

        page.WaitForAssertion(() =>
        {
            Assert.Contains("Demoted to suggest", page.Markup, StringComparison.Ordinal);
            Assert.Contains("Review record", page.Markup, StringComparison.Ordinal);
            Assert.Contains("Synthetic review 3", page.Markup, StringComparison.Ordinal);
        });
    }

    static BunitContext Context(TagStore store)
    {
        var context = new BunitContext();
        context.Services.AddKennyLocalization();
        context.Services.AddSingleton(store);
        context.AddAuthorization().SetAuthorized("tester");
        return context;
    }

    static AngleSharp.Dom.IElement Button(IRenderedComponent<TagsSettingsPage> page, string text) =>
        page.FindAll("button").Single(b => b.TextContent.Trim() == text);
}
