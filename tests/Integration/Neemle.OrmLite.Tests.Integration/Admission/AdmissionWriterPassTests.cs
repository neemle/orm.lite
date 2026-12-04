using System.Diagnostics;
using System.Data.Common;
using Neemle.OrmLite.Tests.Integration.Exclusive;

namespace Neemle.OrmLite.Tests.Integration.Admission;

// ORML-142 S06 (AC-142-09): the SQLite writer gate and a limited slot must not close a hold-and-wait cycle (a flow that
// holds the writer gate and waits for a slot, and a flow that holds the slot and waits for the writer gate). A flow that
// holds an active writer pass for the database is admitted without waiting for a slot and counts as active, so both flows
// finish, in order, with no busy-timeout error. The bound of that rule is the holder flow's own lease parallelism: every
// lease taken inside the pass bypasses (the pass is an AsyncLocal that forks inherit), and nobody else gets past the limit.
// The same two flows in different lanes share one slot only where the provider's default does (SQLite, S10).
public sealed class AdmissionWriterPassTests
{
    private static Task<MemoryDatabase> Database(int limit = 1) => MemoryDatabase.OpenAsync(configure: o =>
    {
        o.BusyTimeoutSeconds = 30;
        o.Admission.Request.MaxActive = limit;
        o.Admission.Background.MaxActive = limit;
    });

    private static async Task<DbConnection> Opened(MemoryDatabase db) =>
        await db.DataSource.OpenConnectionAsync().AsTask().Within();

    // Flow B of the cycle: it takes the only slot, then (once A holds the writer gate) asks for the writer gate A holds.
    // It runs in a flow of its own (no pass inherited) on the given lane and finishes when it has the writer gate and has
    // given everything back.
    private static (Task Flow, Task HoldsSlot, TaskCompletionSource AsksForGate) FlowB(
        MemoryDatabase db, DbLaneKind lane, Func<string, string> log)
    {
        var holds = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asks = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var flow = MemoryDatabase.Flow(async () =>
        {
            using var scope = DbLane.Enter(lane);
            await using var connection = await Opened(db);
            holds.SetResult();
            await asks.Task;
            await using var gate = await db.Provider.EnterWriteAsync(db.DataSource);
            log("B");
        });
        return (flow, holds.Task, asks);
    }

    [Fact(DisplayName = "a flow that holds the writer gate and asks for a lease while another holds the only slot and asks for the writer gate: both finish, A then B, with no busy-timeout error")]
    public async Task The_writer_holder_and_the_slot_holder_both_finish()
    {
        await using var db = await Database();
        var watch = Stopwatch.StartNew();
        var order = new List<string>();
        using var scope = DbLane.Enter(DbLaneKind.Request);
        var (b, bHoldsSlot, bAsks) = FlowB(db, DbLaneKind.Request, step => { lock (order) order.Add(step); return step; });
        await bHoldsSlot.Within();
        await using (var writer = await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within())
        {
            bAsks.SetResult();
            // B now waits for the writer gate A holds; A needs a lease while B holds the only slot.
            await Wait.StaysPending(b);
            await using var lease = await Opened(db);
            lock (order) order.Add("A");
        }

        await b.Within();
        Assert.Equal(["A", "B"], order);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), "a flow waited for the busy timeout");
    }

    // No Admission settings at all: the SQLite default, one slot per database for the Request and Background lanes together.
    private static Task<MemoryDatabase> DefaultDatabase() =>
        MemoryDatabase.OpenAsync(configure: o => o.BusyTimeoutSeconds = 30);

    [Fact(DisplayName = "under the SQLite default (one slot per database for both lanes) the cycle ends the same way with the lanes swapped: A on Background, B on Request")]
    public async Task The_cycle_ends_with_the_lanes_swapped_under_the_default()
    {
        await using var db = await DefaultDatabase();
        var watch = Stopwatch.StartNew();
        var order = new List<string>();
        using var scope = DbLane.Enter(DbLaneKind.Background);
        var (b, bHoldsSlot, bAsks) = FlowB(db, DbLaneKind.Request, step => { lock (order) order.Add(step); return step; });
        await bHoldsSlot.Within();
        await using (var writer = await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within())
        {
            bAsks.SetResult();
            await Wait.StaysPending(b);
            await using var lease = await Opened(db);
            lock (order) order.Add("A");
        }

        await b.Within();
        Assert.Equal(["A", "B"], order);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), "a flow waited for the busy timeout");
    }

    [Fact(DisplayName = "1,000 cycles with the lanes alternating under the SQLite default end with nothing held and nothing queued")]
    public async Task A_thousand_swapped_cycles_leave_nothing_held()
    {
        await using var db = await DefaultDatabase();
        for (var i = 0; i < 1_000; i++)
        {
            var (holderLane, writerLane) = i % 2 == 0
                ? (DbLaneKind.Request, DbLaneKind.Background)
                : (DbLaneKind.Background, DbLaneKind.Request);
            var (b, bHoldsSlot, bAsks) = FlowB(db, holderLane, step => step);
            await bHoldsSlot.Within();
            using var scope = DbLane.Enter(writerLane);
            await using (var writer = await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within())
            {
                bAsks.SetResult();
                await using var lease = await Opened(db);
            }
            await b.Within();
        }

        using var request = DbLane.Enter(DbLaneKind.Request);
        await using var free = await db.DataSource.OpenConnectionAsync().AsTask().Within();
        var queued = MemoryDatabase.Flow(async () =>
        {
            using var inner = DbLane.Enter(DbLaneKind.Background);
            return await Opened(db);
        });
        await Wait.StaysPending(queued);
        await free.DisposeAsync();
        await (await queued.Within()).DisposeAsync();
    }

    [Fact(DisplayName = "under the SQLite default one lane's lease holds the slot of the other lane too")]
    public async Task The_default_slot_is_shared_by_both_lanes()
    {
        await using var db = await DefaultDatabase();
        using var request = DbLane.Enter(DbLaneKind.Request);
        await using var holder = await Opened(db);

        var background = MemoryDatabase.Flow(async () =>
        {
            using var inner = DbLane.Enter(DbLaneKind.Background);
            return await Opened(db);
        });

        await Wait.StaysPending(background);
        await holder.DisposeAsync();
        await (await background.Within()).DisposeAsync();
    }

    [Fact(DisplayName = "a flow without a pass still waits for a slot: the bypass is the writer holder's alone")]
    public async Task A_flow_without_a_pass_waits()
    {
        await using var db = await Database();
        using var scope = DbLane.Enter(DbLaneKind.Request);
        await using var holder = await Opened(db);

        var other = MemoryDatabase.Flow(async () =>
        {
            using var inner = DbLane.Enter(DbLaneKind.Request);
            return await Opened(db);
        });

        await Wait.StaysPending(other);
        await holder.DisposeAsync();
        await (await other.Within()).DisposeAsync();
    }

    [Fact(DisplayName = "the bypasser counts as active: a flow that asks meanwhile is not admitted when the slot holder leaves, only when the bypasser's lease ends")]
    public async Task The_bypasser_counts_as_active()
    {
        await using var db = await Database();
        using var scope = DbLane.Enter(DbLaneKind.Request);
        var slotHolder = await Opened(db);
        await using var writer = await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within();
        var bypasser = await Opened(db);
        var third = MemoryDatabase.Flow(async () =>
        {
            using var inner = DbLane.Enter(DbLaneKind.Request);
            return await Opened(db);
        });
        await Wait.StaysPending(third);

        await slotHolder.DisposeAsync();
        await Wait.StaysPending(third);
        await bypasser.DisposeAsync();

        await (await third.Within()).DisposeAsync();
    }

    [Fact(DisplayName = "a pass holds for its own database only: a writer holder of one database waits for a slot of another")]
    public async Task A_pass_is_for_its_own_database()
    {
        await using var one = await Database();
        await using var other = await Database();
        using var scope = DbLane.Enter(DbLaneKind.Request);
        await using var otherHolder = await Opened(other);
        await using var writer = await one.Provider.EnterWriteAsync(one.DataSource).AsTask().Within();

        var asking = other.DataSource.OpenConnectionAsync().AsTask();

        await Wait.StaysPending(asking);
        await otherHolder.DisposeAsync();
        await (await asking.Within()).DisposeAsync();
    }

    [Fact(DisplayName = "a flow whose writer gate was released no longer bypasses and waits for a slot like anyone")]
    public async Task A_pass_ends_with_the_writer_gate()
    {
        await using var db = await Database();
        using var scope = DbLane.Enter(DbLaneKind.Request);
        await using var holder = await Opened(db);
        var writer = await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within();
        await using (var bypassed = await Opened(db)) Assert.Equal(System.Data.ConnectionState.Open, bypassed.State);
        await writer!.DisposeAsync();

        var asking = db.DataSource.OpenConnectionAsync().AsTask();

        await Wait.StaysPending(asking);
        await holder.DisposeAsync();
        await (await asking.Within()).DisposeAsync();
    }

    [Fact(DisplayName = "the bound is the writer holder's own lease parallelism: four leases forked inside one pass are all admitted at once above a limit of 1, and a flow without a pass stays queued until they end")]
    public async Task The_bound_is_the_writer_holders_own_lease_parallelism()
    {
        const int Forked = 4;
        await using var db = await Database();
        using var scope = DbLane.Enter(DbLaneKind.Request);
        var writer = await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within();
        var allHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var open = 0;

        var forks = Enumerable.Range(0, Forked).Select(_ => Task.Run(async () =>
        {
            await using var lease = await Opened(db);
            if (Interlocked.Increment(ref open) == Forked) allHeld.SetResult();
            await release.Task;
        })).ToArray();
        await allHeld.Task.Within();
        var outsider = MemoryDatabase.Flow(async () =>
        {
            using var inner = DbLane.Enter(DbLaneKind.Request);
            return await Opened(db);
        });

        Assert.Equal(Forked, scope.PeakLeases);
        Assert.Equal(Forked, scope.HeldLeases);
        await Wait.StaysPending(outsider);
        release.SetResult();
        await Task.WhenAll(forks).Within();
        await (await outsider.Within()).DisposeAsync();
        await writer!.DisposeAsync();
    }

    [Fact(DisplayName = "1,000 interleaved iterations of the writer-holder and slot-holder cycle end with nothing held and nothing queued")]
    public async Task A_thousand_interleaved_cycles_leave_nothing_held()
    {
        await using var db = await Database();
        using var scope = DbLane.Enter(DbLaneKind.Request);
        for (var i = 0; i < 1_000; i++)
        {
            var (b, bHoldsSlot, bAsks) = FlowB(db, DbLaneKind.Request, step => step);
            await bHoldsSlot.Within();
            await using (var writer = await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within())
            {
                bAsks.SetResult();
                await using var lease = await Opened(db);
            }
            await b.Within();
        }

        Assert.Equal(0, scope.HeldLeases);
        await using var free = await db.DataSource.OpenConnectionAsync().AsTask().Within();
        var queued = MemoryDatabase.Flow(async () =>
        {
            using var inner = DbLane.Enter(DbLaneKind.Request);
            return await Opened(db);
        });
        await Wait.StaysPending(queued);
        await free.DisposeAsync();
        await (await queued.Within()).DisposeAsync();
    }
}
