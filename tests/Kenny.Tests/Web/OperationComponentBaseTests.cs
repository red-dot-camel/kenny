using Bunit;
using Kenny.Web.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Web;

public sealed class OperationComponentBaseTests
{
    [Fact]
    public void First_render_waits_for_the_initial_load_so_the_prerendered_page_is_not_replaced_by_a_loading_state()
    {
        using var context = new BunitContext();
        context.Services.AddKennyLocalization();
        var release = new TaskCompletionSource();

        var page = context.Render<LoadingProbe>(p => p.Add(c => c.Release, release).Add(c => c.Name, "synthetic"));

        Assert.Empty(page.Markup);
        release.SetResult();
        page.WaitForAssertion(() => Assert.Equal("synthetic:loaded", page.Markup));
    }

    sealed class LoadingProbe : OperationComponentBase
    {
        string _loaded = "";

        [Parameter, EditorRequired] public TaskCompletionSource Release { get; set; } = null!;

        [Parameter, EditorRequired] public string Name { get; set; } = "";

        protected override async Task LoadInitialAsync()
        {
            await Release.Task;
            _loaded = $"{Name}:loaded";
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, _loaded);
    }
}
