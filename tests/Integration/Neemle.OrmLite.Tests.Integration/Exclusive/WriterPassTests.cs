using System.Data.Common;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// The writer pass of the SQLite provider, through its public surface (SqliteProvider.EnterWriteAsync and the gated data
// source of a context): a flow that holds a database's writer gate is let through the gate an acquisition has raised, only
// until the scope is granted, only for that database and only while it holds the writer gate. Without it a unit of work
// that holds a ticket and waits for the writer gate, a writer that holds the gate and waits at the raised database gate and
// the acquirer that waits for the unit of work close a cycle (ORML-141 round 1, L1).
public sealed class WriterPassTests
{
    private static async Task<DbConnection> Opened(MemoryDatabase db) =>
        await db.DataSource.OpenConnectionAsync().AsTask().Within();

    [Fact(DisplayName = "the raw sequence: a flow that holds the writer gate is admitted while the acquisition drains, a unit that " +
        "waits for the writer gate finishes first, the scope is granted after both and a flow without a pass waits")]
    public async Task Pass_admits_the_writer_holder_before_the_grant()
    {
        await using var db = await MemoryDatabase.OpenAsync();
        var writer = await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within();
        Assert.NotNull(writer);
        var unitHoldsTicket = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var unit = MemoryDatabase.Flow(async () =>
        {
            await using var connection = await Opened(db);
            unitHoldsTicket.SetResult();
            await using var gate = await db.Provider.EnterWriteAsync(db.DataSource);
        });
        await unitHoldsTicket.Task.Within();
        await Wait.StaysPending(unit);

        var acquiring = db.AcquireAsync();
        var reader = MemoryDatabase.Flow(() => Opened(db));
        await Wait.StaysPending(reader);
        await using (var admitted = await Opened(db))
            Assert.Equal(System.Data.ConnectionState.Open, admitted.State);
        await Wait.StaysPending(acquiring);

        await writer!.DisposeAsync();
        await unit.Within();
        var scope = await acquiring.Within();
        await Wait.StaysPending(reader);
        await scope.DisposeAsync();
        await (await reader.Within()).DisposeAsync();
    }

    [Fact(DisplayName = "after the grant a writer holder's open waits until the scope is disposed, holding the writer gate, and the" +
        " scope's own maintenance (which takes no writer gate) completes meanwhile")]
    public async Task Pass_is_refused_after_the_grant()
    {
        await using var db = await MemoryDatabase.OpenAsync();
        var scope = await db.AcquireAsync().Within();
        var writer = await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within();

        var opening = db.DataSource.OpenConnectionAsync().AsTask();
        await Wait.StaysPending(opening);
        await scope.Maintenance.AnalyzeAsync().Within();
        await scope.DisposeAsync();
        await (await opening.Within()).DisposeAsync();
        await writer!.DisposeAsync();

    }

    [Fact(DisplayName = "a ticket released during the drain is the grant: a pass holder that enters after it waits until the scope is " +
        "disposed (the grant is decided by the last release, not at the raise)")]
    public async Task The_last_release_of_the_drain_is_the_grant()
    {
        await using var db = await MemoryDatabase.OpenAsync();
        var writer = await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within();
        var ticket = await Opened(db);
        var acquiring = db.AcquireAsync();
        await Wait.StaysPending(acquiring);

        await ticket.DisposeAsync();
        var scope = await acquiring.Within();
        var opening = db.DataSource.OpenConnectionAsync().AsTask();

        await Wait.StaysPending(opening);
        await scope.DisposeAsync();
        await (await opening.Within()).DisposeAsync();
        await writer!.DisposeAsync();
    }

    [Fact(DisplayName = "the pass ends with the writer lease: an open after the lease is disposed waits at the raised gate")]
    public async Task Pass_ends_with_the_lease()
    {
        await using var db = await MemoryDatabase.OpenAsync();
        var held = await Opened(db);
        var writer = await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within();
        var acquiring = db.AcquireAsync();
        await Wait.StaysPending(acquiring);
        await using (await Opened(db)) { }

        await writer!.DisposeAsync();
        var late = db.DataSource.OpenConnectionAsync().AsTask();

        await Wait.StaysPending(late);
        await held.DisposeAsync();
        var scope = await acquiring.Within();
        await Wait.StaysPending(late);
        await scope.DisposeAsync();
        await (await late.Within()).DisposeAsync();
    }

    [Fact(DisplayName = "a pass for one database's gate is not honoured at another database's raised gate")]
    public async Task Pass_belongs_to_one_database()
    {
        await using var first = await MemoryDatabase.OpenAsync();
        await using var second = await MemoryDatabase.OpenAsync();
        var writer = await first.Provider.EnterWriteAsync(first.DataSource).AsTask().Within();
        var held = await Opened(second);
        var acquiring = second.AcquireAsync();
        await Wait.StaysPending(acquiring);

        var opening = second.DataSource.OpenConnectionAsync().AsTask();

        await Wait.StaysPending(opening);
        await using (await Opened(first)) { }
        await held.DisposeAsync();
        var scope = await acquiring.Within();
        await scope.DisposeAsync();
        await (await opening.Within()).DisposeAsync();
        await writer!.DisposeAsync();
    }

    [Fact(DisplayName = "a second writer lease on another database ends without ending the first flow's pass")]
    public async Task Nested_passes_end_independently()
    {
        await using var first = await MemoryDatabase.OpenAsync();
        await using var second = await MemoryDatabase.OpenAsync();
        var outer = await first.Provider.EnterWriteAsync(first.DataSource).AsTask().Within();
        var inner = await second.Provider.EnterWriteAsync(second.DataSource).AsTask().Within();
        await inner!.DisposeAsync();
        var held = await Opened(first);
        var acquiring = first.AcquireAsync();
        await Wait.StaysPending(acquiring);

        await using (var admitted = await Opened(first))
            Assert.Equal(System.Data.ConnectionState.Open, admitted.State);

        await outer!.DisposeAsync();
        await held.DisposeAsync();
        await (await acquiring.Within()).DisposeAsync();
    }

    private static async Task<IAsyncDisposable?> ThroughAnAsyncHelper(MemoryDatabase db) =>
        await db.Provider.EnterWriteAsync(db.DataSource);

    [Fact(DisplayName = "the shape rule: the pass is visible to the caller that awaits EnterWriteAsync itself, and an async helper" +
        " between the two drops it (documented residual)")]
    public async Task Pass_needs_the_caller_to_await_the_gate_itself()
    {
        await using var db = await MemoryDatabase.OpenAsync();
        var held = await Opened(db);
        var acquiring = db.AcquireAsync();
        await Wait.StaysPending(acquiring);

        var direct = await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within();
        await using (var admitted = await Opened(db))
            Assert.Equal(System.Data.ConnectionState.Open, admitted.State);
        await direct!.DisposeAsync();

        var refused = MemoryDatabase.Flow(async () =>
        {
            var inner = await ThroughAnAsyncHelper(db);
            try { return await db.DataSource.OpenConnectionAsync(); }
            finally { await inner!.DisposeAsync(); }
        });
        await Wait.StaysPending(refused);

        await held.DisposeAsync();
        await (await acquiring.Within()).DisposeAsync();
        await (await refused.Within()).DisposeAsync();
    }

    [Fact(DisplayName = "a private in-memory database has no writer gate and no pass, and a plain data source makes none either")]
    public async Task No_key_no_pass()
    {
        await using var db = await MemoryDatabase.OpenAsync();
        await using var priv = await MemoryDatabase.OpenPrivateAsync();
        Assert.Null(await priv.Provider.EnterWriteAsync(priv.DataSource).AsTask().Within());
        var held = await priv.DataSource.OpenConnectionAsync();
        var acquiring = priv.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(20) });
        await Wait.StaysPending(acquiring);
        var opening = priv.DataSource.OpenConnectionAsync().AsTask();
        await Wait.StaysPending(opening);

        await using (var source = MemoryDatabase.PlainSource(db.Name))
        {
            var lease = await db.Provider.EnterWriteAsync(source).AsTask().Within();
            Assert.NotNull(lease);
            await lease!.DisposeAsync();
        }

        await held.DisposeAsync();
        await (await acquiring.Within()).DisposeAsync();
        await (await opening.Within()).DisposeAsync();
    }

    [Fact(DisplayName = "an owned write that starts while the gate is raised waits holding neither the writer gate nor a ticket," +
        " so the acquisition is granted without waiting for it")]
    public async Task Waiting_writers_take_no_ticket_and_no_writer_gate()
    {
        await using var db = await MemoryDatabase.OpenAsync();
        var held = await Opened(db);
        var acquiring = db.AcquireAsync();
        await Wait.StaysPending(acquiring);

        Task maintenance = MemoryDatabase.Flow(() => db.Maintenance.AnalyzeAsync());
        await Wait.StaysPending(maintenance);
        await (await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within())!.DisposeAsync();

        await held.DisposeAsync();
        var scope = await acquiring.Within();
        await Wait.StaysPending(maintenance);
        await scope.DisposeAsync();
        await maintenance.Within();
    }

    [Fact(DisplayName = "a randomized race between the last ticket's release and a pass holder's entry never admits the holder" +
        " after the grant: the holder's connection and the granted scope are never both live")]
    public async Task Pass_is_never_honoured_after_the_grant()
    {
        await using var db = await MemoryDatabase.OpenAsync();
        var random = new Random(141);
        for (var round = 0; round < 1500; round++)
        {
            var writer = await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within();
            var reader = await Opened(db);
            var acquiring = db.AcquireAsync();
            using var go = new ManualResetEventSlim();
            int openSpins = random.Next(0, 300), closeSpins = random.Next(0, 300);
            // The entry inherits this flow's pass; the release is another flow's: the two meet at the gate's lock.
            var opening = Task.Run(async () =>
            {
                go.Wait();
                Thread.SpinWait(openSpins * 20);
                return await db.DataSource.OpenConnectionAsync();
            });
            var closing = MemoryDatabase.Flow(async () =>
            {
                go.Wait();
                Thread.SpinWait(closeSpins * 20);
                await reader.DisposeAsync();
            });
            go.Set();
            await closing.Within();
            await Task.WhenAny(acquiring, opening).Within();

            var admitted = opening.IsCompletedSuccessfully;
            var granted = acquiring.IsCompletedSuccessfully;
            Assert.False(admitted && granted, "round " + round + ": the holder was admitted and the scope granted");
            Assert.True(admitted || granted);
            if (admitted)
            {
                await (await opening).DisposeAsync();
                await writer!.DisposeAsync();
                await (await acquiring.Within()).DisposeAsync();
            }
            else
            {
                var scope = await acquiring.Within();
                await scope.DisposeAsync();
                await (await opening.Within()).DisposeAsync();
                await writer!.DisposeAsync();
            }
        }
    }
}
