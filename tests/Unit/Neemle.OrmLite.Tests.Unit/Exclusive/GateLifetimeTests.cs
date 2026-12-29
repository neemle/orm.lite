using System.Runtime.CompilerServices;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// ORML-445 and ORML-413 (ADR 0abf08b0, D5-D7): what the gate registries must keep while anything uses a database (AC4
// of ORML-445: an evicted gate cannot split one database in two), and what a read of an initialised
// GatedDataSource.Gate costs (AC3: nothing). The registries are the real static ones, so every key is the test's own.
public sealed class GateLifetimeTests
{
    private static void CollectAndSweep()
    {
        for (var round = 0; round < 3; round++)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
        DatabaseGate.SweepRegistry();
        SqliteWriterGate.SweepGates();
    }

    private static string KeyOf(GateRig rig) => rig.Provider.Key!;

    // The gate-wait refusal of the writer gate, read without naming the driver's exception type (the Unit tier
    // references no driver, TierGuardTests): its type and the marker its Data carries.
    private static async Task AssertGateWaitAsync(string key)
    {
        var refused = await Assert.ThrowsAnyAsync<Exception>(
            async () => await SqliteWriterGate.EnterAsync(key, TimeSpan.FromMilliseconds(50), default));

        Assert.Equal("Microsoft.Data.Sqlite.SqliteException", refused.GetType().FullName);
        Assert.True(refused.Data.Contains("orm.sqlite.writer-gate"));
    }

    // The gate is reachable from nothing but the ticket the caller keeps.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<GateTicket> TicketOnlyAsync(string key) =>
        await DatabaseGate.For(key).EnterAsync(default);

    // The scope is the only thing that reaches the database: its rig and context are dropped.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<ExclusiveScope> ScopeOnlyAsync(string key) =>
        await GateRig.Of(key).Maintenance.AcquireExclusiveAsync().Within();

    [Fact(DisplayName = "AC4: a ticket held across a collection and a sweep keeps its gate: a second data source gets"
        + " the same gate and its acquisition waits for the ticket")]
    public async Task Held_ticket_keeps_the_gate()
    {
        var key = GateRig.NewKey();
        var ticket = await TicketOnlyAsync("11:gate-double:" + key);

        CollectAndSweep();
        var second = GateRig.Of(key);
        var acquire = second.Maintenance.AcquireExclusiveAsync();

        Assert.False(acquire.IsCompleted);
        ticket.Release();
        await using var scope = await acquire.Within();
    }

    [Fact(DisplayName = "AC4: an exclusive scope held across a collection and a sweep keeps its gate: a second"
        + " acquirer waits for it and is granted once it is disposed")]
    public async Task Held_scope_keeps_the_gate()
    {
        var key = GateRig.NewKey();
        var scope = await ScopeOnlyAsync(key);

        CollectAndSweep();
        var second = GateRig.Of(key);
        var acquire = second.Maintenance.AcquireExclusiveAsync();

        Assert.False(acquire.IsCompleted);
        await scope.DisposeAsync();
        await using var granted = await acquire.Within();
    }

    [Fact(DisplayName = "the writer gate: a lease held across a collection and a sweep keeps its gate, so a second"
        + " entry times out on the gate wait, and the gate is free again once the lease is disposed")]
    public async Task Held_writer_lease_keeps_the_gate()
    {
        var key = "writer-" + Guid.NewGuid().ToString("N");
        var lease = await SqliteWriterGate.EnterAsync(key, Wait.Bound, default);

        CollectAndSweep();
        await AssertGateWaitAsync(key);
        await lease!.DisposeAsync();
        var next = await SqliteWriterGate.EnterAsync(key, Wait.Bound, default);
        await next!.DisposeAsync();
    }

    // A waiter at the writer gate while the lease it waits for is leaked: nothing reaches the gate but the waiting
    // call.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<ValueTask<IAsyncDisposable?>> WaiterOnLeakedLeaseAsync(string key, CancellationToken ct)
    {
        _ = await SqliteWriterGate.EnterAsync(key, Wait.Bound, default);
        return SqliteWriterGate.EnterAsync(key, Wait.Bound, ct);
    }

    [Fact(DisplayName = "the writer gate: a call waiting for it keeps it, so a gate whose lease is leaked is still"
        + " one gate to the next caller")]
    public async Task Waiting_call_keeps_the_writer_gate()
    {
        var key = "waiter-" + Guid.NewGuid().ToString("N");
        using var cancellation = new CancellationTokenSource();
        var waiting = await WaiterOnLeakedLeaseAsync(key, cancellation.Token);
        Assert.False(waiting.IsCompleted);

        CollectAndSweep();

        await AssertGateWaitAsync(key);
        Assert.False(waiting.IsCompleted);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await waiting);
    }

    // A null key is no dictionary key, so it can register nothing; what is left to pin is that every call gives a gate
    // of its own and that the writer gate takes none. (The global registry count is not compared: another test running
    // at the same moment moves it.)
    [Fact(DisplayName = "a null database key gives a gate of its own on every call, and the writer gate takes none")]
    public async Task Null_key_is_private()
    {
        var first = DatabaseGate.For(null);
        var second = DatabaseGate.For(null);

        Assert.NotSame(first, second);
        Assert.NotSame(first, DatabaseGate.For("null-key-neighbour-" + Guid.NewGuid().ToString("N")));
        Assert.Null(await SqliteWriterGate.EnterAsync(null, TimeSpan.Zero, default));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static DatabaseGate? ReadRepeatedly(GatedDataSource source)
    {
        DatabaseGate? last = null;
        for (var i = 0; i < 100_000; i++) last = source.Gate;
        return last;
    }

    [Fact(DisplayName = "AC3: a read of an initialised GatedDataSource.Gate allocates nothing")]
    public void Initialised_gate_read_allocates_nothing()
    {
        var rig = GateRig.Of();
        var source = Assert.IsType<GatedDataSource>(rig.DataSource);
        var warm = source.Gate;
        ReadRepeatedly(source);
        GC.Collect();
        GC.WaitForPendingFinalizers();

        var before = GC.GetAllocatedBytesForCurrentThread();
        var last = ReadRepeatedly(source);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.Same(warm, last);
    }

    [Theory(DisplayName = "two threads reading the Gate of a fresh data source for the first time get one gate")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task First_read_race_gives_one_gate(bool keyed)
    {
        const int Rounds = 300;
        var rig = GateRig.Of();
        for (var round = 0; round < Rounds; round++)
        {
            var provider = new GateProvider(new GateLog()) { Key = keyed ? KeyOf(rig) + round : null };
            var source = new GatedDataSource(provider, rig.Request, rig.Background, rig.Ops);
            using var barrier = new Barrier(2);
            var gates = new DatabaseGate?[2];

            var reads = Enumerable.Range(0, 2).Select(i => Task.Run(() =>
            {
                barrier.SignalAndWait();
                gates[i] = source.Gate;
            })).ToArray();
            await Task.WhenAll(reads).WaitAsync(Wait.Bound);

            Assert.NotNull(gates[0]);
            Assert.Same(gates[0], gates[1]);
            Assert.Same(gates[0], source.Gate);
        }
    }

    [Fact(DisplayName = "no source file of the library reads AvailableWaitHandle: the gate semaphores hold no"
        + " unmanaged resource and so need no disposal")]
    public void No_wait_handle_is_read()
    {
        var source = Path.Combine(Gates.GeneratorRoslynParseCensusTests.Root(), "src");
        var readers = Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar,
                    StringComparison.Ordinal)
                && File.ReadAllText(f).Contains(".AvailableWaitHandle", StringComparison.Ordinal)).ToArray();

        Assert.Empty(readers);
    }
}
