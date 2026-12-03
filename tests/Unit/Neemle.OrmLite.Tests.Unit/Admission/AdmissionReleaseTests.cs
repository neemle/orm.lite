using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Tests.Unit.Exclusive;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// ORML-142 S04 (AC-142-04, the cases that need no stream): with MaxActive 1 the slot is returned exactly once on every
// way a lease ends, so the next caller is admitted at once; a lease that ends twice returns it once; and a command is
// admitted on the pool its connection came from (the lane it was created in), whatever lane it is run under. The
// UnitOfWork cases and the real driver's CloseConnection are proved on the engines (Integration tier).
public sealed class AdmissionReleaseTests
{
    private static GateRig Rig() => GateRig.Of(options: o =>
    {
        o.Admission.Request.MaxActive = 1;
        o.Admission.Background.MaxActive = 1;
    });

    private static Task AssertSlotIsFreeAsync(GateRig rig, DbLaneKind lane = DbLaneKind.Request) =>
        AdmissionAsserts.SlotIsFreeAsync(rig, lane);

    private static DataTable OneRow()
    {
        var table = new DataTable();
        table.Columns.Add("id", typeof(long));
        table.Rows.Add(1L);
        return table;
    }

    [Fact(DisplayName = "a successful command returns the slot")]
    public async Task A_successful_query_returns_the_slot()
    {
        var rig = Rig();
        using var _ = DbLane.Enter(DbLaneKind.Request);
        await using var command = rig.DataSource.CreateCommand("select 1");

        Assert.Equal(1, await command.ExecuteNonQueryAsync().Within());

        await AssertSlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "a command whose statement fails with a provider error returns the slot, and the failure is the provider's")]
    public async Task A_provider_error_returns_the_slot()
    {
        var rig = Rig();
        var failure = new GateDbException("boom");
        rig.Request.ExecuteFailure = failure;
        using var _ = DbLane.Enter(DbLaneKind.Request);
        await using var command = rig.DataSource.CreateCommand("select 1");

        var thrown = await Assert.ThrowsAsync<GateDbException>(() => command.ExecuteNonQueryAsync());

        Assert.Same(failure, thrown);
        rig.Request.ExecuteFailure = null;
        await AssertSlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "a connection the caller disposes without closing returns the slot")]
    public async Task A_disposed_connection_returns_the_slot()
    {
        var rig = Rig();
        using var _ = DbLane.Enter(DbLaneKind.Request);
        var connection = await rig.DataSource.OpenConnectionAsync().AsTask().Within();
        var waiter = rig.DataSource.OpenConnectionAsync().AsTask();
        await Wait.StaysPending(waiter);

        await connection.DisposeAsync();

        await (await waiter.Within()).DisposeAsync();
        await AssertSlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "an open that fails returns the slot and the failure is the driver's")]
    public async Task A_failed_open_returns_the_slot()
    {
        var rig = Rig();
        var failure = new IOException("open");
        rig.Request.OpenFailure = failure;
        using var _ = DbLane.Enter(DbLaneKind.Request);

        var thrown = await Assert.ThrowsAsync<IOException>(() => rig.DataSource.OpenConnectionAsync().AsTask());

        Assert.Same(failure, thrown);
        rig.Request.OpenFailure = null;
        await AssertSlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "an open whose actor stamp fails returns the slot even when the close raises no state change")]
    public async Task A_failed_stamp_returns_the_slot()
    {
        var rig = Rig();
        var failure = new InvalidOperationException("stamp");
        rig.Provider.StampFailure = failure;
        rig.Request.RaisesStateChanges = false;
        using var _ = DbLane.Enter(DbLaneKind.Request);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => rig.DataSource.OpenConnectionAsync().AsTask());

        Assert.Same(failure, thrown);
        rig.Provider.StampFailure = null;
        rig.Request.RaisesStateChanges = true;
        await AssertSlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "a reader command holds the slot while it is open and returns it when the command is disposed; one that fails returns it at once")]
    public async Task A_reader_command_returns_the_slot_when_it_ends()
    {
        var rig = Rig();
        rig.Request.Rows = OneRow();
        using var _ = DbLane.Enter(DbLaneKind.Request);
        var command = rig.DataSource.CreateCommand("select id");
        var reader = await command.ExecuteReaderAsync().Within();
        var waiter = rig.DataSource.OpenConnectionAsync().AsTask();
        await Wait.StaysPending(waiter);

        await reader.DisposeAsync();
        await command.DisposeAsync();

        await (await waiter.Within()).DisposeAsync();
        rig.Request.ExecuteFailure = new GateDbException("reader");
        await using var failing = rig.DataSource.CreateCommand("select id");
        await Assert.ThrowsAsync<GateDbException>(() => failing.ExecuteReaderAsync());
        rig.Request.ExecuteFailure = null;
        await AssertSlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "a connection that reports broken and then closed returns its slot once: the next waiter is admitted and the one behind it stays queued")]
    public async Task A_broken_connection_returns_the_slot_once()
    {
        var rig = Rig();
        var flows = AdmissionFlows.Start(rig, DbLaneKind.Request, 3, out var scope);
        using var _ = scope;
        var first = (GateConnection)rig.Request.Connections[0];

        first.RaiseBroken();
        await flows.Admitted(1).Within();
        first.Close();
        first.RaiseClosed();

        await Wait.StaysPending(flows.Done[2]);
        Assert.Equal([0, 1], flows.Order);
        Assert.Equal(1, scope.PeakLeases);
        flows.ReleaseAll();
        await Task.WhenAll(flows.Done).Within();
        Assert.Equal(1, scope.PeakLeases);
        await AssertSlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "a connection leased again after its previous lease was left open gives the previous slot back before it asks for another, so it does not wait for itself")]
    public async Task A_second_lease_of_one_connection_does_not_wait_for_the_first()
    {
        var rig = Rig();
        using var _ = DbLane.Enter(DbLaneKind.Request);
        await using var command = rig.DataSource.CreateCommand("select 1");
        rig.Request.RaisesStateChanges = false;
        await command.ExecuteNonQueryAsync().Within();
        rig.Request.RaisesStateChanges = true;

        await command.ExecuteNonQueryAsync().Within();

        await AssertSlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "a command made in the Request lane and run under the Background lane waits on the Request limit, the pool its connection came from")]
    public async Task A_command_is_admitted_on_the_lane_it_was_made_in()
    {
        var rig = Rig();
        var holders = AdmissionFlows.Start(rig, DbLaneKind.Request, 1, out var scope);
        using var _ = scope;
        Task run;
        await using (var command = rig.DataSource.CreateCommand("select 1"))
        {
            using var background = DbLane.Enter(DbLaneKind.Background);
            run = command.ExecuteNonQueryAsync();
            await Wait.StaysPending(run);
            Assert.Equal(0, rig.Background.Opens);

            holders.ReleaseAll();
            await run.Within();
        }
        await Task.WhenAll(holders.Done).Within();
        Assert.Equal(2, rig.Request.Opens);
    }

    [Fact(DisplayName = "a command made in the Background lane and run under the Request lane is not held up by a full Request limit")]
    public async Task A_background_command_run_under_request_is_not_delayed_by_it()
    {
        var rig = Rig();
        var holders = AdmissionFlows.Start(rig, DbLaneKind.Request, 1, out var scope);
        using var _ = scope;
        await using var command = DbLaneSwitch.CreateIn(rig, DbLaneKind.Background);

        var run = command.ExecuteNonQueryAsync();

        Assert.Equal(1, await run.Within());
        Assert.Equal(1, rig.Background.Opens);
        holders.ReleaseAll();
        await Task.WhenAll(holders.Done).Within();
    }
}

internal static class DbLaneSwitch
{
    // A command made while the given lane is current, handed back under the caller's own lane.
    internal static DbCommand CreateIn(GateRig rig, DbLaneKind lane)
    {
        using var _ = DbLane.Enter(lane);
        return rig.DataSource.CreateCommand("select 1");
    }
}
