using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Tests.Unit.Exclusive;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// ORML-142 S05 (AC-142-04, streams and the mixed loop): a streamed read holds its slot from the open until the stream
// ends, however it ends (drained, disposed early, cancelled, failed open), and after 1,000 mixed iterations on a limit
// of 1 no slot is held, none is missing and none was ever handed out twice (the limit was never exceeded).
public sealed class AdmissionStreamReleaseTests
{
    private static GateRig Rig()
    {
        var rig = GateRig.Of(options: o => o.Admission.Request.MaxActive = 1);
        rig.Request.Rows = Rows();
        return rig;
    }

    private static DataTable Rows()
    {
        var table = new DataTable();
        table.Columns.Add("id", typeof(long));
        table.Columns.Add("parent_id", typeof(long));
        for (var i = 1; i <= 3; i++) table.Rows.Add((long)i, DBNull.Value);
        return table;
    }

    private static IAsyncEnumerator<long> Stream(GateRig rig, CancellationToken ct = default) =>
        Governance.Query(rig.Context).StreamColumnAsync<long>(x => x.Id).GetAsyncEnumerator(ct);

    [Fact(DisplayName = "a streamed read holds its slot while it is open: another flow waits, and is admitted when the stream is disposed early")]
    public async Task A_stream_disposed_early_returns_the_slot()
    {
        var rig = Rig();
        using var _ = DbLane.Enter(DbLaneKind.Request);
        var stream = Stream(rig);
        Assert.True(await stream.MoveNextAsync().AsTask().Within());
        var waiter = rig.DataSource.OpenConnectionAsync().AsTask();
        await Wait.StaysPending(waiter);

        await stream.DisposeAsync();

        await (await waiter.Within()).DisposeAsync();
        await AdmissionAsserts.SlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "a streamed read read to its end returns the slot")]
    public async Task A_drained_stream_returns_the_slot()
    {
        var rig = Rig();
        using var _ = DbLane.Enter(DbLaneKind.Request);
        await using (var stream = Stream(rig))
            while (await stream.MoveNextAsync().AsTask().Within())
            {
            }

        await AdmissionAsserts.SlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "a streamed read abandoned by its cancellation returns the slot")]
    public async Task A_cancelled_stream_returns_the_slot()
    {
        var rig = Rig();
        using var _ = DbLane.Enter(DbLaneKind.Request);
        using var cancel = new CancellationTokenSource();
        await using (var stream = Stream(rig, cancel.Token))
        {
            Assert.True(await stream.MoveNextAsync().AsTask().Within());
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream.MoveNextAsync().AsTask());
        }

        await AdmissionAsserts.SlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "a streamed read whose open fails, or whose actor stamp fails, returns the slot")]
    public async Task A_stream_that_fails_to_open_returns_the_slot()
    {
        var rig = Rig();
        using var _ = DbLane.Enter(DbLaneKind.Request);
        rig.Request.OpenFailure = new IOException("open");
        await using (var stream = Stream(rig))
            await Assert.ThrowsAnyAsync<Exception>(() => stream.MoveNextAsync().AsTask().Within());
        rig.Request.OpenFailure = null;
        await AdmissionAsserts.SlotIsFreeAsync(rig);

        rig.Provider.StampFailure = new InvalidOperationException("stamp");
        rig.Request.RaisesStateChanges = false;
        await using (var stream = Stream(rig))
            await Assert.ThrowsAnyAsync<Exception>(() => stream.MoveNextAsync().AsTask().Within());
        rig.Provider.StampFailure = null;
        rig.Request.RaisesStateChanges = true;
        await AdmissionAsserts.SlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "a streamed read that waits in the queue and is cancelled there returns nothing it never took")]
    public async Task A_queued_stream_cancelled_takes_nothing()
    {
        var rig = Rig();
        var holders = AdmissionFlows.Start(rig, DbLaneKind.Request, 1, out var scope);
        using var _ = scope;
        using var cancel = new CancellationTokenSource();
        await using var stream = Stream(rig, cancel.Token);
        var first = stream.MoveNextAsync().AsTask();
        await Wait.StaysPending(first);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => first.Within());
        holders.ReleaseAll();
        await Task.WhenAll(holders.Done).Within();
        await AdmissionAsserts.SlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "1,000 mixed iterations from eight concurrent flows on a limit of 1 end with nothing held, and the limit was never exceeded")]
    public async Task A_thousand_concurrent_mixed_iterations_leave_nothing_held()
    {
        var rig = Rig();
        using var scope = DbLane.Enter(DbLaneKind.Request);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(worker => Task.Run(async () =>
        {
            for (var i = 0; i < 125; i++) await OneIterationAsync(rig, (worker * 7 + i) % 7);
        })).ToArray()).Within();

        Assert.Equal(1, scope.PeakLeases);
        Assert.Equal(0, scope.HeldLeases);
        await AdmissionAsserts.SlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "1,000 mixed iterations with every kind of failure, one after the other, return the slot each time")]
    public async Task A_thousand_sequential_mixed_iterations_with_failures_return_the_slot_each_time()
    {
        var rig = Rig();
        using var scope = DbLane.Enter(DbLaneKind.Request);
        for (var i = 0; i < 1_000; i++)
        {
            switch (i % 5)
            {
                case 0:
                    rig.Request.OpenFailure = new IOException("open");
                    await Assert.ThrowsAsync<IOException>(() => rig.DataSource.OpenConnectionAsync().AsTask());
                    rig.Request.OpenFailure = null;
                    break;
                case 1:
                    rig.Provider.StampFailure = new InvalidOperationException("stamp");
                    rig.Request.RaisesStateChanges = i % 2 == 0;
                    await Assert.ThrowsAsync<InvalidOperationException>(() => rig.DataSource.OpenConnectionAsync().AsTask());
                    rig.Provider.StampFailure = null;
                    rig.Request.RaisesStateChanges = true;
                    break;
                case 2:
                    rig.Request.ExecuteFailure = new GateDbException("execute");
                    await using (var command = rig.DataSource.CreateCommand("select 1"))
                        await Assert.ThrowsAsync<GateDbException>(() => command.ExecuteNonQueryAsync());
                    rig.Request.ExecuteFailure = null;
                    break;
                case 3:
                    await OneIterationAsync(rig, 3);
                    break;
                default:
                    await OneIterationAsync(rig, 1);
                    break;
            }
            Assert.True(rig.DataSource.OpenConnectionAsync() is { IsCompleted: true } open && await Free(open),
                $"iteration {i}: the slot was not returned");
        }

        await AdmissionAsserts.SlotIsFreeAsync(rig);
        // The count is exact, not merely non-positive: three callers at once get exactly one slot.
        var probe = AdmissionFlows.Start(rig, DbLaneKind.Request, 3, out var probeScope);
        using var __ = probeScope;
        Assert.Equal([0], probe.Order);
        Assert.False(probe.Admitted(1).IsCompleted);
        Assert.False(probe.Admitted(2).IsCompleted);
        probe.ReleaseAll();
        await Task.WhenAll(probe.Done).Within();
        Assert.Equal([0, 1, 2], probe.Order);

        static async Task<bool> Free(ValueTask<DbConnection> open)
        {
            await (await open).DisposeAsync();
            return true;
        }
    }

    // One of seven ways a flow uses and gives back a connection.
    private static async Task OneIterationAsync(GateRig rig, int kind)
    {
        switch (kind)
        {
            case 0:
                await using (var command = rig.DataSource.CreateCommand("select 1")) await command.ExecuteNonQueryAsync();
                break;
            case 1:
                await (await rig.DataSource.OpenConnectionAsync()).DisposeAsync();
                break;
            case 2:
                await using (var stream = Stream(rig))
                    while (await stream.MoveNextAsync()) { }
                break;
            case 3:
                await using (var stream = Stream(rig)) await stream.MoveNextAsync();
                break;
            case 4:
                using (var cancel = new CancellationTokenSource())
                await using (var stream = Stream(rig, cancel.Token))
                {
                    await stream.MoveNextAsync();
                    await cancel.CancelAsync();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream.MoveNextAsync().AsTask());
                }
                break;
            case 5:
                using (var cancel = new CancellationTokenSource())
                {
                    var open = rig.DataSource.OpenConnectionAsync(cancel.Token).AsTask();
                    await cancel.CancelAsync();
                    try { await (await open).DisposeAsync(); }
                    catch (OperationCanceledException) { }
                }
                break;
            default:
                var connection = (GateConnection)await rig.DataSource.OpenConnectionAsync();
                connection.RaiseBroken();
                connection.Close();
                await connection.DisposeAsync();
                break;
        }
    }
}
