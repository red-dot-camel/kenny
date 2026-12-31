using Microsoft.AspNetCore.Components;

namespace Kenny.Web.Components;

/// <summary>Loads what a page shows before its first render, so the interactive page matches the prerendered one.</summary>
public abstract class InitialLoadComponentBase : ComponentBase
{
    bool _initialLoaded;

    /// <summary>
    /// Loads what the first render shows. It completes before the component first renders, so when the circuit starts
    /// the interactive page replaces the prerendered HTML with the same content, not a loading state or empty form.
    /// Parameters, including cascading ones, are already set; use it instead of <c>OnInitializedAsync</c> for the
    /// data a page needs to look the same after the handoff.
    /// </summary>
    protected virtual Task LoadInitialAsync() => Task.CompletedTask;

    public override async Task SetParametersAsync(ParameterView parameters)
    {
        if (_initialLoaded)
        {
            await base.SetParametersAsync(parameters);
            return;
        }
        parameters.SetParameterProperties(this);
        await LoadInitialAsync();
        _initialLoaded = true;
        await base.SetParametersAsync(ParameterView.Empty);
    }
}
