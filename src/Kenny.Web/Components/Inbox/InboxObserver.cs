using Kenny.Core.Jobs;
using Kenny.Web.Access;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;

namespace Kenny.Web.Components.Inbox;

/// <summary>Refreshes an inbox view when persisted jobs change.</summary>
public abstract class InboxObserver : OperationComponentBase, IDisposable
{
    // Blazor supplies injected properties before component initialization.
    [Inject] JobInbox Inbox { get; set; } = null!;
    [Inject] JobAccess Access { get; set; } = null!;
    [Inject] JobEvents Events { get; set; } = null!;
    [CascadingParameter] Task<AuthenticationState>? Authentication { get; set; }

    protected JobInboxSnapshot? Snapshot { get; private set; }
    bool _disposed;
    bool _initialLoaded;
    bool _refreshAfterInitial;
    int _version;

    protected override async Task LoadInitialAsync()
    {
        Events.Changed += OnChanged;
        if (TakePrerendered() is { } prerendered)
        {
            var version = ++_version;
            var caller = Authentication is null ? null : KennyClaims.SignedIn((await Authentication).User);
            var snapshot = await Access.FilterAsync(prerendered, caller, CancellationToken.None);
            if (!_disposed && version == _version && !ResetCircuit.IsStale)
                Snapshot = snapshot;
            _refreshAfterInitial = true;
        }
        else
            await RefreshCoreAsync();
        _initialLoaded = true;
    }

    protected override Task OnInitializedAsync() =>
        _refreshAfterInitial ? RefreshAsync() : Task.CompletedTask;

    /// <summary>
    /// Returns what prerendering handed over, so the interactive view starts with the prerendered content instead of
    /// blanking it until the first load finishes.
    /// </summary>
    protected virtual JobInboxSnapshot? TakePrerendered() => null;

    /// <summary>Called during prerendering with the loaded snapshot, so the view can hand over what it shows.</summary>
    protected virtual void HandOver(JobInboxSnapshot snapshot)
    {
    }

    void OnChanged(object? sender, string jobId) => _ = InvokeAsync(async () =>
    {
        if (!_initialLoaded)
        {
            _refreshAfterInitial = true;
            return;
        }
        await RefreshAsync();
    });

    async Task RefreshAsync()
    {
        using var operation = await Gate.EnterAsync(CancellationToken.None);
        await RefreshCoreAsync();
        if (!_disposed && !ResetCircuit.IsStale)
            StateHasChanged();
    }

    async Task RefreshCoreAsync()
    {
        if (_disposed || ResetCircuit.IsStale)
            return;
        var version = ++_version;
        var caller = Authentication is null ? null : KennyClaims.SignedIn((await Authentication).User);
        var snapshot = await Access.FilterAsync(await Inbox.GetAsync(CancellationToken.None), caller, CancellationToken.None);
        if (_disposed || version != _version)
            return;
        Snapshot = snapshot;
        if (!RendererInfo.IsInteractive)
            HandOver(snapshot);
    }

    public void Dispose()
    {
        _disposed = true;
        Events.Changed -= OnChanged;
        GC.SuppressFinalize(this);
    }
}
