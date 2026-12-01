// Provenance (ORML-141, FULL, round 1): reviewer-authored test source, placed unchanged except this header. It FAILS at
// the head of the chain (7604eea) for the stated reason; DEV fixes the implementation and the test must then pass unedited
// (section 803.8: never deleted, never weakened).
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

public sealed class AttackAcquisitionCleanupBoundTests
{
    [Fact]
    public async Task A_timed_out_acquisition_does_not_wait_indefinitely_for_undo()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: "EXIT");
        var exitStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseExit = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        rig.Ops.OnExecute = async (text, token) =>
        {
            if (text != "EXIT") return;
            exitStarted.TrySetResult();

            // Cooperates if a repair supplies a cleanup cancellation token.
            // The test's release signal also guarantees bounded teardown.
            await releaseExit.Task.WaitAsync(token).Within();
        };

        var held = await rig.OpenAsync().Within();
        var acquiring = rig.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = TimeSpan.FromMilliseconds(100) });

        try
        {
            await exitStarted.Task.Within();

            var winner = await Task.WhenAny(
                acquiring, Task.Delay(TimeSpan.FromSeconds(1))).Within();

            Assert.Same(acquiring, winner);
            await Assert.ThrowsAsync<TimeoutException>(() => acquiring.Within()).Within();
        }
        finally
        {
            releaseExit.TrySetResult();

            _ = await Record.ExceptionAsync(async () =>
            {
                var scope = await acquiring.Within();
                await scope.DisposeAsync().AsTask().Within();
            }).Within();

            await held.DisposeAsync().AsTask().Within();
        }
    }
}
