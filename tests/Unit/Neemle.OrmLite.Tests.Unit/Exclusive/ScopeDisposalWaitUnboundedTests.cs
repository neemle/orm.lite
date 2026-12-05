// Provenance (ORML-373, section 803 FULL, finding R4): reviewer-authored test source, placed unchanged.
namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// ORML-373: the disposal's wait for the running call is unbounded. Every existing pending-check uses the 300 ms
// Wait.Margin, so nothing today distinguishes an unbounded wait from one cut after a second.
public sealed class ScopeDisposalWaitUnboundedTests
{
    private const string Exit = "EXIT";

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact(DisplayName = "a call still running after any plausible bound still ends the scope only after it ends")]
    public async Task The_disposal_wait_for_the_running_call_is_not_bounded()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: Exit);
        var started = Gate();
        var release = Gate();
        rig.Ops.OnExecute = async (text, _) =>
        {
            if (text != "vacuum") return;
            started.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(5));
            rig.Log.Add("vacuum-done");
        };
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var running = scope.Maintenance.VacuumAsync();
        await started.Task.Within();
        var disposing = scope.DisposeAsync().AsTask();

        await Task.Delay(1200);

        Assert.Equal(0, rig.Log.Count("execute:" + Exit));
        Assert.False(Assert.Single(rig.Ops.Connections).IsDisposed);

        release.TrySetResult();
        await running.Within();
        await disposing.Within();

        Assert.Equal(1, rig.Log.Count("execute:" + Exit));
        Assert.True(rig.Log.IndexOf("vacuum-done") < rig.Log.IndexOf("execute:" + Exit));
    }
}
