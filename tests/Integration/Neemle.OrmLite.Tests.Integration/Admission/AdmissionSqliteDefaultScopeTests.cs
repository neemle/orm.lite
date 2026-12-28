using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Exclusive;
using Neemle.OrmLite.Tests.Integration.Joins;

namespace Neemle.OrmLite.Tests.Integration.Admission;

// ORML-142 TL review delta (AC-142-07, AC-142-09 and AC-142-11 on a real SQLite file with the DEFAULT admission limit of
// one connection per database, never widened): the exclusive scope, the writer gate and the spelling of one file, which
// the legacy tests that used to prove them run with a larger explicit limit (the shared harness of ORML-142 S11, option B)
// and so no longer prove under the default.
public sealed class AdmissionSqliteDefaultScopeTests
{
    private static Task<ExclusiveDatabase> Open(Action<OrmLiteOptions>? configure = null) =>
        ExclusiveDatabase.OpenAsync("sqlite", configure, defaultAdmission: true);

    // A read that records when it was admitted. The open is called here, on the caller's thread, so the call has reached
    // the queue (or been admitted) when it returns: the arrival order is the call order, with no sleep.
    private static Task QueuedRead(OrmContext context, int index, ConcurrentQueue<int> order,
        ConcurrentQueue<(int Index, DbConnection Connection)> finished)
    {
        var open = context.DataSource.OpenConnectionAsync();
        return CompleteAsync(open, index, order, finished);
    }

    private static async Task CompleteAsync(ValueTask<DbConnection> open, int index, ConcurrentQueue<int> order,
        ConcurrentQueue<(int Index, DbConnection Connection)> finished)
    {
        await using var connection = await open;
        order.Enqueue(index);
        await Waits.ExecAsync(connection, "SELECT count(*) FROM it_join_authors");
        finished.Enqueue((index, connection));
        await Task.Delay(TimeSpan.FromSeconds(2));
    }

    // The slot is free and is exactly one: a connection is granted at once, a second caller waits for it, and is served
    // when it is closed.
    private static async Task AssertOneFreeSlot(ExclusiveDatabase db)
    {
        var only = await db.Context.DataSource.OpenConnectionAsync().AsTask().Within();
        var next = AdmissionEngine.Read(db.Context);
        await Waits.StaysPending(next);
        await only.DisposeAsync();
        Assert.Equal(3, await next.Within());
    }

    [Fact(DisplayName = "the default slot held and two reads queued, then an exclusive acquisition: the scope is granted after the three in arrival order, a checkpoint runs inside it, a new read waits at the gate until the scope is disposed, and the slot is free at the end")]
    public async Task The_scope_waits_for_the_held_and_the_queued_and_holds_back_a_new_read()
    {
        await using var db = await Open();
        var order = new ConcurrentQueue<int>();
        var holder = await db.Context.DataSource.OpenConnectionAsync().AsTask().Within();
        order.Enqueue(0);
        var finished = new ConcurrentQueue<(int Index, DbConnection Connection)>();
        var first = QueuedRead(db.Context, 1, order, finished);
        var second = QueuedRead(db.Context, 2, order, finished);
        await Waits.StaysPending(first);
        Assert.Equal([0], order.ToArray());

        var acquire = db.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(30) });
        // A connection opens in far less than the margin, so the gate is raised once the acquisition has stayed pending.
        await Waits.StaysPending(acquire);
        var late = AdmissionEngine.Read(db.Context);
        await Waits.StaysPending(late);

        await holder.DisposeAsync();
        await using var scope = await acquire.Within();
        await Task.Delay(TimeSpan.FromMilliseconds(500));

        Assert.Equal([0, 1, 2], order.ToArray());
        Assert.Equal([1, 2], finished.Select(read => read.Index).ToArray());
        Assert.All(finished, read => Assert.Equal(ConnectionState.Closed, read.Connection.State));
        await Task.WhenAll(first, second).Within();
        await Waits.StaysPending(late);
        var checkpoint = await scope.Maintenance.CheckpointAsync().Within();
        Assert.Equal(MaintenanceStatus.Completed, checkpoint.Status);
        await Waits.StaysPending(late);

        await scope.DisposeAsync();
        Assert.Equal(3, await late.Within());
        await AssertOneFreeSlot(db);
    }

    [Fact(DisplayName = "a second unit of work on the context queues for the slot the first holds and completes once the first has committed, with no busy error even past the busy timeout; a write that meets another process's write lock gets the ordinary busy error after the busy timeout and gives its slot back")]
    public async Task The_writer_gate_queues_and_a_foreign_lock_is_the_ordinary_busy_error()
    {
        await using var db = await Open(o => o.BusyTimeoutSeconds = 1);
        var first = await UnitOfWork.BeginAsync(db.Context).Within();
        var second = AdmissionEngine.Flow(() => UnitOfWork.BeginAsync(db.Context));

        // The busy timeout is 1 second: a begin that waited at the writer gate, as it does when nothing queues it, would
        // have failed with the busy error by now.
        await Assert.ThrowsAsync<TimeoutException>(() => second.WaitAsync(TimeSpan.FromSeconds(1.6)));
        await first.CommitAsync();
        await first.DisposeAsync();
        await using var started = await second.Within();
        await started.CommitAsync();
        await started.DisposeAsync();

        await using var foreign = await db.RawAsync();
        await Waits.ExecAsync(foreign, "BEGIN IMMEDIATE");
        var clock = Stopwatch.StartNew();
        var refusal = await Assert.ThrowsAsync<SqliteException>(async () => await JoinAuthorOrm.InsertAsync(db.Context,
            new JoinAuthor { Id = Guid.Parse("30000000-0000-0000-0000-000000000009"), Name = "Dune" }).Within());
        clock.Stop();

        Assert.Equal(5, refusal.SqliteErrorCode);
        Assert.DoesNotContain("single-writer gate", refusal.Message, StringComparison.Ordinal);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0.8, 15);
        await Waits.ExecAsync(foreign, "ROLLBACK");
        await AssertOneFreeSlot(db);
        await JoinAuthorOrm.InsertAsync(db.Context,
            new JoinAuthor { Id = Guid.Parse("30000000-0000-0000-0000-000000000009"), Name = "Dune" });
        Assert.Equal(4, await db.CountAuthorsAsync());
    }

    [Fact(DisplayName = "the flow that holds the writer gate reads at once while another flow's unit of work holds the only slot and waits for that gate, instead of waiting for it")]
    public async Task The_holder_of_the_writer_gate_is_not_queued_behind_the_slot()
    {
        await using var db = await Open();
        var writer = await db.Context.Provider.EnterWriteAsync(db.Context.DataSource).AsTask().Within();
        Assert.NotNull(writer);
        var begin = AdmissionEngine.Flow(() => UnitOfWork.BeginAsync(db.Context));
        await Waits.StaysPending(begin);
        var other = AdmissionEngine.Read(db.Context);
        await Waits.StaysPending(other);

        // The slot is held by the begin that waits for the gate this flow holds: a read of this flow that waited for the
        // slot would wait for itself.
        var read = await Waits.ReadCountAsync(db.Context).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(3, read);
        await writer!.DisposeAsync();
        await using var started = await begin.Within();
        await started.DisposeAsync();
        Assert.Equal(3, await other.Within());
    }

    [Fact(DisplayName = "a symlink and a relative spelling of one database file share its one slot: a read through either waits while a lease on the file is held")]
    public async Task Spellings_of_one_file_share_one_slot()
    {
        await using var db = await Open();
        var file = new SqliteConnectionStringBuilder(db.ConnectionString).DataSource;
        var link = file + ".link";
        try
        {
            File.CreateSymbolicLink(link, file);
        }
        catch (Exception refusal) when (refusal is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // A volume that does not allow links: the path with a dot segment is the nearest other spelling.
            link = Path.Combine(Path.GetDirectoryName(file)!, ".", Path.GetFileName(file));
        }

        await AssertSharesTheSlot(db, link);
        await AssertSharesTheSlot(db, Path.GetRelativePath(Directory.GetCurrentDirectory(), file));
    }

    private static async Task AssertSharesTheSlot(ExclusiveDatabase db, string spelling)
    {
        await using var other = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Pooling = false, Path = spelling });
        var holder = await db.Context.DataSource.OpenConnectionAsync().AsTask().Within();

        var read = AdmissionEngine.Read(other);
        await Waits.StaysPending(read);
        await holder.DisposeAsync();

        Assert.Equal(3, await read.Within());
    }
}
