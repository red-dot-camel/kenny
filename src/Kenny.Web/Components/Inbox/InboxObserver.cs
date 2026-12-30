using Kenny.Core.Jobs;
using Microsoft.AspNetCore.Components;

namespace Kenny.Web.Components.Inbox;

/// <summary>Refreshes an inbox view when persisted jobs change.</summary>
public abstract class InboxObserver : OperationComponentBase, IDisposable
{
    // Blazor supplies injected properties before component initialization.
    [Inject] JobInbox Inbox { get; set; } = null!;
    [Inject] JobEvents Events { get; set; } = null!;

    protected JobInboxSnapshot? Snapshot { get; private set; }
    bool _disposed;
    int _version;

    protected override async Task OnInitializedAsync()
    {
        Events.Changed += OnChanged;
        Snapshot = TakePrerendered();
        await RefreshAsync();
    }

    /// <summary>
    /// Returns what prerendering handed over, so the interactive view starts with the prerendered content instead of
    /// blanking it until the first load finishes.
    /// </summary>
    protected virtual JobInboxSnapshot? TakePrerendered() => null;

    /// <summary>Called during prerendering with the loaded snapshot, so the view can hand over what it shows.</summary>
    protected virtual void HandOver(JobInboxSnapshot snapshot)
    {
    }

    void OnChanged(object? sender, string jobId) => _ = InvokeAsync(RefreshAsync);

    async Task RefreshAsync()
    {
        using var operation = await Gate.EnterAsync(CancellationToken.None);
        if (_disposed || ResetCircuit.IsStale)
            return;
        var version = ++_version;
        var snapshot = await Inbox.GetAsync(CancellationToken.None);
        if (_disposed || version != _version)
            return;
        Snapshot = snapshot;
        if (!RendererInfo.IsInteractive)
            HandOver(snapshot);
        StateHasChanged();
    }

    public void Dispose()
    {
        _disposed = true;
        Events.Changed -= OnChanged;
        GC.SuppressFinalize(this);
    }
}
