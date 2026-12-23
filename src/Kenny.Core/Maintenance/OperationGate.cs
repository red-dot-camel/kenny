namespace Kenny.Core.Maintenance;

/// <summary>Excludes a destructive maintenance operation from other application work.</summary>
public sealed class OperationGate
{
    readonly Lock _sync = new();
    int _active;
    bool _maintenance;
    TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Enters ordinary work, or returns null while maintenance is running.</summary>
    public IDisposable? TryEnter()
    {
        lock (_sync)
        {
            if (_maintenance)
                return null;
            _active++;
            return new Lease(this, maintenance: false);
        }
    }

    /// <summary>Enters ordinary work, waiting until an active maintenance operation finishes.</summary>
    public async ValueTask<IDisposable> EnterAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task wait;
            lock (_sync)
            {
                if (!_maintenance)
                {
                    _active++;
                    return new Lease(this, maintenance: false);
                }
                wait = _released.Task;
            }
            await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Enters maintenance only when no other work is active.</summary>
    public IDisposable? TryBeginMaintenance()
    {
        lock (_sync)
        {
            if (_maintenance || _active != 0)
                return null;
            _maintenance = true;
            _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return new Lease(this, maintenance: true);
        }
    }

    void Leave(bool maintenance)
    {
        TaskCompletionSource? released = null;
        lock (_sync)
        {
            if (maintenance)
            {
                _maintenance = false;
                released = _released;
            }
            else
                _active--;
        }
        released?.TrySetResult();
    }

    sealed class Lease(OperationGate owner, bool maintenance) : IDisposable
    {
        int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                owner.Leave(maintenance);
        }
    }
}
