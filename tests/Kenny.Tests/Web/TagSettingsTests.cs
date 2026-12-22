using Bunit;
using Kenny.Core.Tags;
using Kenny.Web.Components.Pages.Settings;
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
