using Bunit;
using Kenny.Core.Ai;
using Kenny.Core.Jobs;
using Kenny.Core.Rules;
using Kenny.Core.Tags;
using Kenny.Web.Components.Review;
using Microsoft.AspNetCore.Components;

namespace Kenny.Tests.Web;

public sealed class MetadataFieldsTests : BunitContext
{
    public MetadataFieldsTests()
    {
        Services.AddKennyLocalization();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void Empty_fields_are_hidden_but_zero_false_and_held_back_values_remain_visible()
    {
        var draft = new ReviewDraft
        {
            Title = "Synthetic",
            Fields =
            [
                new() { Name = "Amount", Value = "0" },
                new() { Name = "Flag", Value = "false" },
                new() { Name = "Empty" },
                new() { Name = "Suggested" },
            ],
        };
        var target = ReviewTarget.Field("Suggested");
        var suggestion = new ValueCheck(target, "example", "", EvidenceGrade.Open, target, ValueGrade.HeldBack, null);
        IEnumerable<ValueCheck> HeldBack(TargetKind kind, string? name) =>
            kind == TargetKind.Field && name == "Suggested" ? [suggestion] : [];

        var editor = Render<MetadataFields>(p => p.Add(c => c.Draft, draft).Add(c => c.HeldBackFor, HeldBack));

        Assert.NotEmpty(editor.FindAll("#title, #date, #correspondent, #tag, #summary"));
        Assert.Equal(5, editor.FindAll("#title, #date, #correspondent, #tag, #summary").Count);
        Assert.Empty(editor.FindAll("#type, #field-2"));
        Assert.Equal("0", editor.Find("#field-0").GetAttribute("value"));
        Assert.Equal("false", editor.Find("#field-1").GetAttribute("value"));
        Assert.NotEmpty(editor.FindAll("#field-3"));
        Assert.Contains("Checks held back:", editor.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Add_field_filters_available_fields_and_removal_clears_the_value()
    {
        var draft = new ReviewDraft { Fields = [new() { Name = "Invoice number" }, new() { Name = "Amount" }] };
        var changes = 0;
        var editor = Render<MetadataFields>(p => p.Add(c => c.Draft, draft)
            .Add(c => c.ImmediateChanges, true)
            .Add(c => c.Changed, EventCallback.Factory.Create(this, () => changes++)));

        editor.FindAll("button").Single(b => b.TextContent.Trim() == "+ Add field").Click();
        editor.Find("#field-search").Input("invoice");
        Assert.Single(editor.FindAll("button"), b => b.TextContent == "Invoice number");
        Assert.DoesNotContain("Document type</button>", editor.Markup, StringComparison.Ordinal);
        editor.FindAll("button").Single(b => b.TextContent == "Invoice number").Click();
        editor.Find("#field-0").Input("123");
        editor.Find("button[aria-label='Remove Invoice number']").Click();

        Assert.Equal("", draft.Fields[0].Value);
        Assert.Empty(editor.FindAll("#field-0"));
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task Pending_tag_is_committed_once_and_title_counter_appears_near_limit()
    {
        var draft = new ReviewDraft { Title = new string('a', 110) };
        var editor = Render<MetadataFields>(p => p.Add(c => c.Draft, draft).Add(c => c.ImmediateChanges, true));

        Assert.DoesNotContain("/ 128", editor.Markup, StringComparison.Ordinal);
        editor.Find("#title").Input(new string('a', 111));
        Assert.Contains("111 / 128", editor.Markup, StringComparison.Ordinal);
        editor.Find("#tag").Input(" Synthetic ");
        await editor.InvokeAsync(() => editor.Instance.CommitPendingTagAsync());
        await editor.InvokeAsync(() => editor.Instance.CommitPendingTagAsync());
        Assert.Equal(["Synthetic"], draft.Tags);
    }

    [Fact]
    public void Inbox_edit_keeps_the_draft_unchanged_until_the_field_commits()
    {
        var draft = new ReviewDraft { Title = "Original" };
        var changes = 0;
        var editor = Render<MetadataFields>(p => p.Add(c => c.Draft, draft)
            .Add(c => c.Changed, EventCallback.Factory.Create(this, () => changes++)));

        editor.Find("#title").Input(new string('a', 111));
        Assert.Equal("Original", draft.Title);
        Assert.Contains("111 / 128", editor.Markup, StringComparison.Ordinal);
        editor.Find("#title").Change("Edited");
        Assert.Equal("Edited", draft.Title);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Filled_and_suggested_tags_show_their_independent_signals()
    {
        var draft = new ReviewDraft { Title = "Synthetic", Tags = ["Family"] };
        var target = ReviewTarget.Tag("Family");
        var filled = new ValueCheck(
            target, "Family", "Erika Muster", EvidenceGrade.Verbatim, target, ValueGrade.Review, null,
            "Erika is the recipient.", [TagSignal.Model, TagSignal.Text], TaggingVerdictKind.Yes);
        var suggested = filled with
        {
            Grade = ValueGrade.HeldBack,
            Reason = ReviewReason.ModelDisagrees,
            Signals = [TagSignal.Text],
            Detail = "Another person is meant.",
            Verdict = TaggingVerdictKind.No,
            Value = "Garage",
            Target = ReviewTarget.Tag("Garage"),
        };
        IEnumerable<ValueCheck> Checks(string name) => name == "Family" ? [filled] : [];
        IEnumerable<ValueCheck> HeldBack(TargetKind kind, string? name) =>
            kind == TargetKind.Tag ? [suggested] : [];

        var editor = Render<MetadataFields>(p => p.Add(c => c.Draft, draft)
            .Add(c => c.TagChecks, Checks)
            .Add(c => c.HeldBackFor, HeldBack));
        Assert.Empty(editor.FindAll("#tag-why"));

        editor.Find("button[aria-label='Why Family?']").Click();
        Assert.Contains("Signals: tagging rule, text match.", editor.Find("#tag-why").TextContent, StringComparison.Ordinal);
        Assert.Contains("AI: Erika is the recipient.", editor.Find("#tag-why").TextContent, StringComparison.Ordinal);

        editor.Find("button[aria-label='Why Garage?']").Click();
        Assert.Contains("AI says no: Another person is meant.", editor.Find("#tag-why").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_suggested_tag_is_added_or_dismissed_and_then_gone()
    {
        var draft = new ReviewDraft { Title = "Synthetic" };
        ValueCheck Suggestion(string name) => new(
            ReviewTarget.Tag(name), name, "", EvidenceGrade.Verbatim, ReviewTarget.Tag(name), ValueGrade.HeldBack, ReviewReason.OneTagSignal);
        IEnumerable<ValueCheck> HeldBack(TargetKind kind, string? name) =>
            kind == TargetKind.Tag ? [Suggestion("Home"), Suggestion("Pets"), Suggestion("Travel"), Suggestion("Work")] : [];
        var saved = 0;
        var editor = Render<MetadataFields>(p => p.Add(c => c.Draft, draft)
            .Add(c => c.HeldBackFor, HeldBack)
            .Add(c => c.UseSuggestion, check => draft.Tags.Add(check.Value))
            .Add(c => c.Changed, () => saved++));

        await editor.Find("button[aria-label='Add suggested tag Home']").ClickAsync(new());
        await editor.Find("button[aria-label='Dismiss suggested tag Pets']").ClickAsync(new());
        await editor.Find("button[aria-label='Add suggested tag Travel']").KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Delete" });

        Assert.Equal(["Home"], draft.Tags);
        Assert.Equal(["Pets", "Travel"], draft.RejectedTags);
        Assert.Equal(2, saved);
        Assert.Equal("Work", Assert.Single(editor.FindAll("[data-suggestion]")).GetAttribute("data-suggestion"));
        Assert.Empty(editor.FindAll("#add-all-tags"));

    }
}
