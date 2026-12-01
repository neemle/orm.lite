// Provenance (ORML-141, FULL, round 1): reviewer-authored test source, placed unchanged except this header. It FAILS at
// the head of the chain (7604eea) for the stated reason; DEV fixes the implementation and the test must then pass unedited
// (section 803.8: never deleted, never weakened).
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

public sealed class AttackExclusiveFailureContractTests
{
    [Fact]
    public async Task Cleanup_failure_does_not_replace_the_original_enter_failure()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: "EXIT");
        var original = new IOException("original enter failure");
        var cleanup = new IOException("connection disposal failure");

        rig.Ops.OnExecute = (text, _) =>
            text == "ENTER" ? Task.FromException(original) : Task.CompletedTask;
        rig.Ops.DisposeFailure = cleanup;

        var observed = await Record.ExceptionAsync(
            () => rig.Maintenance.AcquireExclusiveAsync(
                new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(2) }).Within())
            .Within();

        Assert.Same(original, observed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancellation_before_the_zero_ticket_grant_is_observed(bool duringEnter)
    {
        var rig = duringEnter
            ? GateRig.Of(enter: "ENTER", exit: "EXIT")
            : GateRig.Of();

        using var caller = new CancellationTokenSource();

        if (duringEnter)
        {
            rig.Ops.OnExecute = (text, _) =>
            {
                if (text == "ENTER") caller.Cancel();
                return Task.CompletedTask;
            };
        }
        else
        {
            rig.Ops.OnOpen = _ =>
            {
                caller.Cancel();
                return Task.CompletedTask;
            };
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            var scope = await rig.Maintenance.AcquireExclusiveAsync(
                new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(2) },
                caller.Token).Within();

            // Dispose an incorrectly granted scope before reporting the failure.
            await scope.DisposeAsync().AsTask().Within();
        }).Within();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Oversized_timeout_is_supported_or_rejected_by_its_public_name(bool maximum)
    {
        var rig = GateRig.Of();
        var timeout = maximum ? TimeSpan.MaxValue : TimeSpan.FromDays(50);

        var error = await Record.ExceptionAsync(async () =>
        {
            var scope = await rig.Maintenance.AcquireExclusiveAsync(
                new ExclusiveRequest { Timeout = timeout }).Within();
            await scope.DisposeAsync().AsTask().Within();
        }).Within();

        if (error is null) return;

        var validation = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("Timeout", validation.ParamName);
    }

    [Fact]
    public async Task Captured_maintenance_cannot_acquire_after_its_scope_is_disposed()
    {
        var rig = GateRig.Of();
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var captured = scope.Maintenance;
        await scope.DisposeAsync().AsTask().Within();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
        {
            var unexpected = await captured.AcquireExclusiveAsync(
                new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(2) }).Within();

            await unexpected.DisposeAsync().AsTask().Within();
        }).Within();
    }
}
