using Kenny.Core.Maintenance;

namespace Kenny.Tests.Maintenance;

public sealed class OperationGateTests
{
    [Fact]
    public void Maintenance_and_ordinary_work_are_mutually_exclusive()
    {
        var gate = new OperationGate();
        using var first = gate.TryEnter();
        using var second = gate.TryEnter();
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Null(gate.TryBeginMaintenance());

        first.Dispose();
        first.Dispose();
        Assert.Null(gate.TryBeginMaintenance());
        second.Dispose();
        using var maintenance = gate.TryBeginMaintenance();
        Assert.NotNull(maintenance);
        Assert.Null(gate.TryBeginMaintenance());
        Assert.Null(gate.TryEnter());

        maintenance.Dispose();
        using var after = gate.TryEnter();
        Assert.NotNull(after);
    }

    [Fact]
    public async Task Work_waits_until_maintenance_has_finished()
    {
        var gate = new OperationGate();
        using var maintenance = gate.TryBeginMaintenance();
        Assert.NotNull(maintenance);
        var work = gate.EnterAsync(TestContext.Current.CancellationToken).AsTask();
        Assert.False(work.IsCompleted);

        maintenance.Dispose();

        using var lease = await work;
        Assert.Null(gate.TryBeginMaintenance());
    }

    [Fact]
    public async Task Waiting_work_can_be_cancelled()
    {
        var gate = new OperationGate();
        using var maintenance = gate.TryBeginMaintenance();
        using var cancellation = new CancellationTokenSource();
        var work = gate.EnterAsync(cancellation.Token).AsTask();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work);
    }
}
