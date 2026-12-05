using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

public sealed class AttackScopeConcurrencyTests
{
    [Fact]
    public async Task A_second_scope_command_waits_for_the_first()
    {
        var rig = GateRig.Of();
        var started = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        rig.Ops.OnExecute = async (text, _) =>
        {
            if (text != "vacuum") return;
            started.TrySetResult();
            await release.Task.Within();
        };

        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var first = scope.Maintenance.VacuumAsync();
        Task<CheckpointResult>? second = null;

        try
        {
            await started.Task.Within();
            second = scope.Maintenance.CheckpointAsync();

            await Wait.StaysPending(second);
            Assert.Equal(0, rig.Log.Count("execute:checkpoint"));
        }
        finally
        {
            release.TrySetResult();
            await first.Within();

            if (second is not null)
                await second.Within();

            await scope.DisposeAsync().AsTask().Within();
        }
    }

    [Fact]
    public async Task Disposal_waits_for_an_in_flight_scope_command()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: "EXIT");
        var started = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        rig.Ops.OnExecute = async (text, _) =>
        {
            if (text != "vacuum") return;
            started.TrySetResult();
            await release.Task.Within();
        };

        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var running = scope.Maintenance.VacuumAsync();
        Task? disposing = null;

        try
        {
            await started.Task.Within();
            disposing = scope.DisposeAsync().AsTask();

            await Wait.StaysPending(disposing);
            Assert.Equal(0, rig.Log.Count("execute:EXIT"));
            Assert.False(Assert.Single(rig.Ops.Connections).IsDisposed);
        }
        finally
        {
            release.TrySetResult();
            await running.Within();

            if (disposing is not null)
                await disposing.Within();

            await scope.DisposeAsync().AsTask().Within();
        }
    }
}
