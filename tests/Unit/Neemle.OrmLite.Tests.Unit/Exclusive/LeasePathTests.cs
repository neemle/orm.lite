using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// AC-141-10: each of the ways a connection is leased (an ordinary open, a command of the data source, a streamed read)
// enters the database gate before the connection opens and frees its ticket when the lease ends, when the open fails
// and when the actor stamp fails. The gate's state is read from outside: an acquisition is granted at once only when no
// ticket is held.
public sealed class LeasePathTests
{
    private static DataTable OneRow()
    {
        var table = new DataTable();
        table.Columns.Add("id", typeof(long));
        table.Columns.Add("parent_id", typeof(long));
        table.Rows.Add(1L, DBNull.Value);
        return table;
    }

    private static async Task AssertNoTicketIsHeldAsync(GateRig rig)
    {
        var acquire = rig.Maintenance.AcquireExclusiveAsync();
        Assert.True(acquire.IsCompleted, "the gate still waits for a connection that was released");
        await (await acquire).DisposeAsync();
    }

    [Fact(DisplayName = "an ordinary open that fails frees its ticket, and the failure is the one the driver raised")]
    public async Task Failed_open_frees_the_ticket()
    {
        var rig = GateRig.Of();
        var failure = new IOException("open");
        rig.Background.OpenFailure = failure;

        var thrown = await Assert.ThrowsAsync<IOException>(() => rig.DataSource.OpenConnectionAsync().AsTask());

        Assert.Same(failure, thrown);
        await AssertNoTicketIsHeldAsync(rig);
    }

    [Fact(DisplayName = "an ordinary open whose actor stamp fails frees its ticket even when the close raises no state" +
        " change")]
    public async Task Failed_stamp_frees_the_ticket()
    {
        var rig = GateRig.Of();
        var failure = new InvalidOperationException("stamp");
        rig.Provider.StampFailure = failure;
        rig.Background.RaisesStateChanges = false;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => rig.DataSource.OpenConnectionAsync()
            .AsTask());

        Assert.Same(failure, thrown);
        rig.Provider.StampFailure = null;
        await AssertNoTicketIsHeldAsync(rig);
    }

    [Fact(DisplayName = "an ordinary open enters the gate before it opens: while the gate is raised it opens no" +
        " connection at all")]
    public async Task Ordinary_open_enters_before_it_opens()
    {
        var rig = GateRig.Of();
        await using var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();

        var open = rig.DataSource.OpenConnectionAsync();

        Assert.False(open.IsCompleted);
        Assert.Equal(0, rig.Background.Opens);
        Assert.DoesNotContain("open:background", rig.Log.Entries);
        await scope.DisposeAsync();
        await (await open.AsTask().Within()).DisposeAsync();
    }

    [Fact(DisplayName = "a command of the data source takes part in the gate: it waits while the gate is raised and frees" +
        " its ticket when it ends")]
    public async Task Command_takes_part()
    {
        var rig = GateRig.Of();
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        await using var command = rig.DataSource.CreateCommand("select 1");

        var run = command.ExecuteNonQueryAsync();

        Assert.False(run.IsCompleted);
        Assert.Equal(0, rig.Background.Opens);
        await scope.DisposeAsync();
        Assert.Equal(1, await run.Within());
        await AssertNoTicketIsHeldAsync(rig);
    }

    [Fact(DisplayName = "a connection leased again while its previous lease is still current gives up the previous" +
        " lease's ticket")]
    public async Task Prior_lease_gives_up_its_ticket()
    {
        var rig = GateRig.Of();
        await using var command = rig.DataSource.CreateCommand("select 1");
        rig.Background.RaisesStateChanges = false;
        await command.ExecuteNonQueryAsync().Within();
        rig.Background.RaisesStateChanges = true;

        await command.ExecuteNonQueryAsync().Within();

        await AssertNoTicketIsHeldAsync(rig);
    }

    [Fact(DisplayName = "a streamed read holds its ticket from the open until the stream is disposed")]
    public async Task Stream_holds_a_ticket_until_disposed()
    {
        var rig = GateRig.Of();
        rig.Background.Rows = OneRow();
        await using var stream = Governance.Query(rig.Context).StreamColumnAsync<long>(x => x.Id)
            .GetAsyncEnumerator();
        Assert.True(await stream.MoveNextAsync().AsTask().Within());

        var acquire = rig.Maintenance.AcquireExclusiveAsync();

        Assert.False(acquire.IsCompleted);
        await stream.DisposeAsync();
        await using var scope = await acquire.Within();
    }

    [Fact(DisplayName = "a streamed read enters the gate before it opens: while the gate is raised it opens no connection" +
        " and it goes on once the scope is disposed")]
    public async Task Stream_enters_before_it_opens()
    {
        var rig = GateRig.Of();
        rig.Background.Rows = OneRow();
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        await using var stream = Governance.Query(rig.Context).StreamColumnAsync<long>(x => x.Id)
            .GetAsyncEnumerator();

        var first = stream.MoveNextAsync().AsTask();

        await Wait.StaysPending(first);
        Assert.Equal(0, rig.Background.Opens);
        await scope.DisposeAsync();
        Assert.True(await first.Within());
    }

    [Fact(DisplayName = "a streamed read whose open fails frees its ticket")]
    public async Task Stream_failed_open_frees_the_ticket()
    {
        var rig = GateRig.Of();
        rig.Background.OpenFailure = new IOException("open");
        await using var stream = Governance.Query(rig.Context).StreamColumnAsync<long>(x => x.Id)
            .GetAsyncEnumerator();

        await Assert.ThrowsAnyAsync<Exception>(() => stream.MoveNextAsync().AsTask().Within());

        await AssertNoTicketIsHeldAsync(rig);
    }

    [Fact(DisplayName = "a streamed read whose actor stamp fails frees its ticket even when the close raises no state" +
        " change")]
    public async Task Stream_failed_stamp_frees_the_ticket()
    {
        var rig = GateRig.Of();
        rig.Provider.StampFailure = new InvalidOperationException("stamp");
        rig.Background.RaisesStateChanges = false;
        await using var stream = Governance.Query(rig.Context).StreamColumnAsync<long>(x => x.Id)
            .GetAsyncEnumerator();

        await Assert.ThrowsAnyAsync<Exception>(() => stream.MoveNextAsync().AsTask().Within());

        rig.Provider.StampFailure = null;
        await AssertNoTicketIsHeldAsync(rig);
    }

    [Fact(DisplayName = "a streamed read whose actor stamp fails and whose connection then fails to dispose still frees" +
        " its ticket, so the gate is not left waiting for it")]
    public async Task Stream_failed_stamp_and_failed_dispose_frees_the_ticket()
    {
        var rig = GateRig.Of();
        rig.Provider.StampFailure = new InvalidOperationException("stamp");
        rig.Background.RaisesStateChanges = false;
        rig.Background.DisposeFailure = new InvalidOperationException("dispose");
        await using var stream = Governance.Query(rig.Context).StreamColumnAsync<long>(x => x.Id)
            .GetAsyncEnumerator();

        await Assert.ThrowsAnyAsync<Exception>(() => stream.MoveNextAsync().AsTask().Within());

        rig.Provider.StampFailure = null;
        rig.Background.DisposeFailure = null;
        await AssertNoTicketIsHeldAsync(rig);
    }
}
