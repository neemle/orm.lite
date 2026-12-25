using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Integration.DataOps;
using static Neemle.OrmLite.Tests.Integration.DataOps.Dop;

namespace Neemle.OrmLite.Tests.Integration.TableReads;

// ORML-291 I4 and I5 on a real engine: a stream of a table by name reads one row at a time and holds none of the rows it has
// passed (a weak reference to the first row is dead long before the table ends), ends on every path with the lease returned, and
// inside a unit of work borrows the unit's connection and transaction. The size is a count of rows, never a time.
public sealed class IntegrationTableReadStreamTests
{
    private const int Size = 20000;

    private static async Task<DataOpDb> SeedAsync(string engine, int rows = Size)
    {
        var db = await DataOpDb.OpenAsync(engine);
        await db.ApplyAsync(b => b.CreateTable("tr_big", t => t
            .Column("id", ColumnType.Int64, false, true)
            .Column("name", ColumnType.Text)));
        await db.Scratch.ExecuteAsync(db.Postgres
            ? $"INSERT INTO tr_big SELECT g, 'n' || g FROM generate_series(1, {rows}) AS g"
            : $"WITH RECURSIVE s(g) AS (SELECT 1 UNION ALL SELECT g + 1 FROM s WHERE g < {rows}) INSERT INTO tr_big SELECT g, 'n' || g FROM s");
        return db;
    }

    // The row is touched only in synchronous methods, whose frames are gone when the test collects: the claim is about the stream,
    // not about what an async frame of the test keeps alive.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference TrackCurrent(QueryStreamEnumerator<TableRow> rows)
    {
        Assert.Equal(1L, rows.Current["id"]);
        return new WeakReference(rows.Current);
    }

    private static async Task<long> AdvanceAsync(QueryStreamEnumerator<TableRow> rows, long count)
    {
        var done = 0L;
        while (done < count && await rows.MoveNextAsync()) done++;
        return done;
    }

    private static TableReadOptions ById => new() { OrderBy = [new TableOrder("id")] };

    [SkippableTheory(DisplayName = "ORML-291 AC4 AC11 a large table streams in order without being materialised: the first row is not held while the stream reads on, and every row arrives once")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_large_table_streams_without_materialising(string engine)
    {
        await using var db = await SeedAsync(engine);

        await using var rows = db.Db.StreamTableAsync("tr_big", ById).GetAsyncEnumerator();
        Assert.True(await rows.MoveNextAsync());
        var first = TrackCurrent(rows);
        var seen = 1 + await AdvanceAsync(rows, Size / 2 - 1);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var firstFreed = !first.IsAlive;
        seen += await AdvanceAsync(rows, int.MaxValue);

        Assert.Equal(Size, seen);
        Assert.True(firstFreed, "the stream kept the rows it had passed");
    }

    [SkippableTheory(DisplayName = "ORML-291 AC11 creating a stream opens nothing, an early dispose and a cancelled token end it with the lease returned, and the same context reads again")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Every_ending_returns_the_lease(string engine)
    {
        await using var db = await SeedAsync(engine, 500);
        var stream = db.Db.StreamTableAsync("tr_big", ById);
        Assert.DoesNotContain(db.Sink.Statements, s => s.Kind == StatementKind.Read);

        await using (var early = stream.GetAsyncEnumerator())
        {
            Assert.True(await early.MoveNextAsync());
            Assert.Equal(1L, early.Current["id"]);
        }
        using var cancel = new CancellationTokenSource();
        await using (var cancelled = db.Db.StreamTableAsync("tr_big", ById, cancel.Token).GetAsyncEnumerator())
        {
            Assert.True(await cancelled.MoveNextAsync());
            await cancel.CancelAsync();
            await Assert.ThrowsAsync<QueryStreamCanceledException>(async () => await cancelled.MoveNextAsync());
        }

        Assert.Equal(500, (await db.Db.ReadTableAsync("tr_big")).Rows.Count);
        var again = 0;
        await foreach (var _ in stream) again++;
        Assert.Equal(500, again);
    }

    [SkippableTheory(DisplayName = "ORML-291 AC11 each enumeration of one stream plans afresh: a column added between two enumerations is read by the second and not by the first")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_second_enumeration_reads_the_table_as_it_is_then(string engine)
    {
        await using var db = await SeedAsync(engine, 2);
        var stream = db.Db.StreamTableAsync("tr_big", ById);

        var first = new List<int>();
        await foreach (var row in stream) first.Add(row.Count);
        await db.Scratch.ExecuteAsync("ALTER TABLE tr_big ADD COLUMN extra text");
        var second = new List<int>();
        await foreach (var row in stream) second.Add(row.Count);

        Assert.Equal([2, 2], first);
        Assert.Equal([3, 3], second);
    }

    [SkippableTheory(DisplayName = "ORML-291 AC11 a table the catalogue refuses fails the stream at its first advance as InvalidRequest with the TableReadException as the cause, and the lease is returned")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_refusal_is_found_at_the_first_advance(string engine)
    {
        await using var db = await SeedAsync(engine, 3);
        var before = await SessionsAsync(db);
        var stream = db.Db.StreamTableAsync("no_such_table");

        await using var enumerator = stream.GetAsyncEnumerator();
        var failure = await Assert.ThrowsAsync<QueryStreamException>(async () => await enumerator.MoveNextAsync());

        Assert.Equal(QueryStreamError.InvalidRequest, failure.Error);
        var cause = Assert.IsType<TableReadException>(failure.InnerException?.InnerException ?? failure.InnerException);
        Assert.Equal(TableReadError.UnknownTable, cause.Error);
        Assert.Equal(3, (await db.Db.ReadTableAsync("tr_big")).Rows.Count);
        Assert.Equal(before, await SessionsAsync(db));
    }

    // The server sessions on this database (PostgreSQL only, counted from outside; SQLite has no session to count): a connection
    // a failed stream did not return stays open and shows here.
    private static async Task<long> SessionsAsync(DataOpDb db) => db.Postgres
        ? long.Parse((await db.Scratch.ScalarAsync("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database()"))!, System.Globalization.CultureInfo.InvariantCulture)
        : 0;

    [SkippableTheory(DisplayName = "ORML-291 AC11 in a unit of work a buffered read and a stream see the unit's uncommitted row on its connection, a second stream on the connection is refused, and a rollback restores the table")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_unit_reads_its_own_uncommitted_rows(string engine)
    {
        await using var db = await SeedAsync(engine, 3);

        await using (var unit = await UnitOfWork.BeginAsync(db.Db))
        {
            await unit.ExecuteAsync(new Insert(new TableRef("tr_big"), [new ColumnRef("id"), new ColumnRef("name")],
                [new ValuesRow([new IntLit(99), new StringLit("inside")])]));

            Assert.Equal(new long[] { 1, 2, 3, 99 }, (await unit.ReadTableAsync("tr_big", ById)).Rows.Select(r => (long)r["id"]!));
            var streamed = new List<long>();
            await using (var first = unit.StreamTableAsync("tr_big", ById).GetAsyncEnumerator())
            {
                Assert.True(await first.MoveNextAsync());
                streamed.Add((long)first.Current["id"]!);
                await using var second = unit.StreamTableAsync("tr_big").GetAsyncEnumerator();
                var refused = await Assert.ThrowsAsync<QueryStreamException>(async () => await second.MoveNextAsync());
                Assert.Equal(QueryStreamError.ConcurrentStream, refused.Error);
                while (await first.MoveNextAsync()) streamed.Add((long)first.Current["id"]!);
            }
            Assert.Equal(new long[] { 1, 2, 3, 99 }, streamed);
        }

        Assert.Equal(new long[] { 1, 2, 3 }, (await db.Db.ReadTableAsync("tr_big", ById)).Rows.Select(r => (long)r["id"]!));
    }

    [SkippableFact(DisplayName = "ORML-291 AC13 on a read replica a table read of ForReads() runs on the replica and writes nothing")]
    public async Task ForReads_reads_the_replica()
    {
        await using var run = await RunStatement.RunDatabase.OpenAsync("postgres", replica: true);
        await run.SeedAsync((1, "on primary", 1, null));
        await PostgresServer.ExecAsync(run.Replica!, "INSERT INTO rs_items (id, name, rank) VALUES (2, 'on replica', 1)");

        var primary = await run.Db.ReadTableAsync(RunStatement.RunItem.Table);
        var replica = await run.Db.ForReads().ReadTableAsync(RunStatement.RunItem.Table);
        var streamed = new List<string>();
        await foreach (var row in run.Db.ForReads().StreamTableAsync(RunStatement.RunItem.Table)) streamed.Add((string)row["name"]!);

        Assert.Equal(new[] { "on primary" }, primary.Rows.Select(r => (string)r["name"]!));
        Assert.Equal(new[] { "on replica" }, replica.Rows.Select(r => (string)r["name"]!));
        Assert.Equal(new[] { "on replica" }, streamed);
        Assert.Equal(1, await run.CountAsync());
    }

    [SkippableTheory(DisplayName = "ORML-291 AC11 a stream of a context whose data source is gated for another provider is ResourceMismatch at creation")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_gate_of_another_provider(string engine)
    {
        await using var db = await SeedAsync(engine, 3);
        ISqlProvider other = engine == "sqlite" ? PostgresProvider.Instance : Sqlite.SqliteProvider.Instance;
        await using var context = new OrmContext(db.Db.DataSource, other);

        var mismatch = Assert.Throws<QueryStreamException>(() => context.StreamTableAsync("tr_big"));

        Assert.Equal(QueryStreamError.ResourceMismatch, mismatch.Error);
    }
}
