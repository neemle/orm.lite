// Provenance (ORML-141, FULL, round 1): reviewer-authored test source, placed unchanged except this header and the Skip
// constant with its use. Both tests are HELD (section 803.8) and allow-listed in tests/unit-allowlist.txt: the recorded TL ruling
// says calls on one scope are sequential, documented and not enforced; ORML-373 owes the decision or the enforcement.
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

public sealed class AttackScopeConcurrencyTests
{
    private const string Held = "HELD (section 803.8): ORML-373 owes the serialization of the commands and the disposal of one "
        + "exclusive scope (ORML-141 FULL round 1, finding L4).";

    [Fact(Skip = Held)]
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

    [Fact(Skip = Held)]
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
