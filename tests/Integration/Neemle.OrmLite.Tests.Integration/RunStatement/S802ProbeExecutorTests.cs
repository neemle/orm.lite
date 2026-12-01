using System.Diagnostics;
using System.Text;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// SCRATCH audit probe (never merged): the typed-statement executor on real SQLite and PostgreSQL with a pooled data
// source of at most 3 connections (PostgreSQL), driven through success, cancellation, a throwing map, a refusal and
// units that fail or roll back; a leaked connection, reader or writer gate shows as a pool timeout or a hang.
public sealed class S802ProbeExecutorTests(ITestOutputHelper output)
{
    private readonly StringBuilder _report = new();

    private void Say(string line)
    {
        _report.AppendLine(line);
        output.WriteLine(line);
        Console.WriteLine("S802 " + line);
    }

    private static async Task<(OrmContext Db, Func<DbConnectionFactory> Raw, IAsyncDisposable Cleanup, string Cs)> OpenPooledAsync(string engine, int pool)
    {
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
        if (engine == "sqlite")
        {
            var files = new SqliteFiles();
            var path = files.Path("probe.db");
            var raw = "Data Source=" + path + ";Pooling=False";
            await using (var connection = new SqliteConnection(raw))
            {
                await connection.OpenAsync();
                await SqliteFiles.ExecAsync(connection, RunItem.Create);
            }
            var options = new OrmLiteOptions { Provider = "sqlite", Path = path, Pooling = true };
            return (await OrmLite.OpenAsync(options), () => new DbConnectionFactory(raw, false), new Cleanup(files, null), raw);
        }
        var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await PostgresServer.ExecAsync(database, RunItem.Create);
        var pooled = new NpgsqlConnectionStringBuilder(database) { Pooling = true, MaxPoolSize = pool, MinPoolSize = 0, Timeout = 6 }.ConnectionString;
        var pg = new OrmLiteOptions { Provider = "postgres", ConnectionString = pooled, Pooling = true };
        return (await OrmLite.OpenAsync(pg), () => new DbConnectionFactory(database, true), new Cleanup(null, server), database);
    }

    private sealed class Cleanup(SqliteFiles? files, PostgresServer? server) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            NpgsqlConnection.ClearAllPools();
            files?.Dispose();
            if (server is not null) await server.DisposeAsync();
        }
    }

    private readonly record struct DbConnectionFactory(string Cs, bool Pg)
    {
        public System.Data.Common.DbConnection Open() => Pg ? new NpgsqlConnection(Cs) : new SqliteConnection(Cs);
    }

    private static async Task<long> CountAsync(DbConnectionFactory raw)
    {
        await using var connection = raw.Open();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM rs_items";
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task SeedAsync(DbConnectionFactory raw, int rows)
    {
        await using var connection = raw.Open();
        await connection.OpenAsync();
        for (var i = 1; i <= rows; i++)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO rs_items (id, name, rank, code) VALUES (" + i + ", 'n" + i % 5 + "', 1, 'c" + i + "')";
            await command.ExecuteNonQueryAsync();
        }
    }

    private static int OpenFileDescriptors()
    {
        try { return Directory.GetFileSystemEntries("/proc/self/fd").Length; }
        catch (Exception) { return -1; }
    }

    private static long Heap()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        return GC.GetTotalMemory(true);
    }

    private static async Task<T> Within<T>(Task<T> task, int seconds, string what)
    {
        var done = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(seconds)));
        if (done != task) throw new TimeoutException(what + " did not finish in " + seconds + " s: a gate or a connection is held");
        return await task;
    }

    [SkippableTheory(DisplayName = "S802 probe: mixed success, cancellation, throwing map, refusal and failing units leave no connection, reader or gate held")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Mixed_calls_leave_nothing_held(string engine)
    {
        var (db, rawOf, cleanup, _) = await OpenPooledAsync(engine, 3);
        var raw = rawOf();
        await using var _c = cleanup;
        await SeedAsync(raw, 40);
        var all = new Select([new ColumnRef("id"), new ColumnRef("name"), new ColumnRef("rank"), new ColumnRef("code")], new TableRef(RunItem.Table),
            null, new OrderBy([new OrderTerm(new ColumnRef("id"), false)]));
        var compiled = StatementCompiler.Compile(all, db.Provider, StatementKind.Read);
        var update = RunTrees.Update("n1", 2);
        var duplicate = RunTrees.Insert(1000, "dup", "c1");

        var fdBefore = OpenFileDescriptors();
        var threadsBefore = Process.GetCurrentProcess().Threads.Count;
        const int rounds = 300;
        for (var phase = 0; phase < 2; phase++)
        {
            // phase 0 is warm-up
            var count = phase == 0 ? 30 : rounds;
            var heapBefore = phase == 1 ? Heap() : 0;
            for (var i = 0; i < count; i++)
            {
                Assert.Equal(40, (await db.RowsAsync(all, RunItem.Map)).Count);
                Assert.Equal(40, (await db.RowsAsync(compiled, RunItem.Map)).Count);
                Assert.Equal(40, await db.ScalarAsync<long>(new Select([new Call(Fn.Count, [new Star()])], new TableRef(RunItem.Table))));
                Assert.True(await db.ExecuteAsync(update) > 0);

                // Cancelled before the call and in the middle of the rows.
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.RowsAsync(all, RunItem.Map, new CancellationToken(true)));
                using (var cts = new CancellationTokenSource())
                {
                    var seen = 0;
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.RowsAsync(all, r =>
                    {
                        if (++seen == 3) cts.Cancel();
                        return RunItem.Map(r);
                    }, cts.Token));
                    Assert.Equal(3, seen);
                }

                // A map that throws, a refusal, a constraint violation inside a unit that is then disposed.
                await Assert.ThrowsAsync<InvalidOperationException>(() => db.RowsAsync<int>(all, _ => throw new InvalidOperationException("map")));
                try { _ = db.ExecuteAsync(new Select([new RawSql(null, "1")], new TableRef(RunItem.Table))); Assert.Fail("a RawSql tree was not refused at the call"); }
                catch (ArgumentException) { }
                await using (var unit = await UnitOfWork.BeginAsync(db))
                {
                    Assert.True(await unit.ExecuteAsync(update) > 0);
                    await Assert.ThrowsAsync<ConstraintViolationException>(() => unit.ExecuteAsync(duplicate));
                }
                await using (var unit = await UnitOfWork.BeginAsync(db))
                {
                    using var cts = new CancellationTokenSource();
                    var seen = 0;
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unit.RowsAsync(all, r =>
                    {
                        if (++seen == 2) cts.Cancel();
                        return RunItem.Map(r);
                    }, cts.Token));
                }
                await using (var unit = await UnitOfWork.BeginAsync(db))
                {
                    Assert.True(await unit.ExecuteAsync(update) > 0);
                    Assert.Equal(40, (await unit.RowsAsync(compiled, RunItem.Map)).Count);
                }
            }
            if (phase == 1)
            {
                var heapAfter = Heap();
                Say($"{engine}: {rounds} rounds (about {rounds * 14} executor calls): heap before={heapBefore} after={heapAfter} delta={heapAfter - heapBefore} B ({(heapAfter - heapBefore) / (double)(rounds * 14):F1} B/call)");
            }
        }
        var fdAfter = OpenFileDescriptors();
        var threadsAfter = Process.GetCurrentProcess().Threads.Count;
        Say($"{engine}: file descriptors {fdBefore}->{fdAfter}, threads {threadsBefore}->{threadsAfter}");

        // The gate and the pool still work: a write and a read finish at once, on the context and in a unit.
        Assert.True(await Within(db.ExecuteAsync(update), 5, "write after the rounds") > 0);
        Assert.Equal(40, await Within(db.ScalarAsync<long>(new Select([new Call(Fn.Count, [new Star()])], new TableRef(RunItem.Table))), 5, "read after the rounds"));
        if (engine == "postgres")
        {
            await using var admin = new NpgsqlConnection(raw.Cs);
            await admin.OpenAsync();
            await using var cmd = admin.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid()";
            var sessions = Convert.ToInt64(await cmd.ExecuteScalarAsync());
            Say($"postgres: server sessions of this database while the pooled context is open: {sessions} (pool maximum 3)");
            Assert.True(sessions <= 3);
            await using var states = admin.CreateCommand();
            states.CommandText = "SELECT state, count(*) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid() GROUP BY state";
            await using var reader = await states.ExecuteReaderAsync();
            while (await reader.ReadAsync()) Say("postgres: session state " + reader.GetValue(0) + " x " + reader.GetValue(1));
        }
        await db.DisposeAsync();
        if (engine == "postgres")
        {
            NpgsqlConnection.ClearAllPools();
            await using var admin = new NpgsqlConnection(raw.Cs);
            await admin.OpenAsync();
            await Task.Delay(500);
            await using var cmd = admin.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid()";
            var left = Convert.ToInt64(await cmd.ExecuteScalarAsync());
            Say($"postgres: sessions left after the context is disposed and the pools are cleared: {left}");
            Assert.Equal(0, left);
        }
        File.AppendAllText(Path.Combine(Path.GetTempPath(), "s802-probe.txt"), _report.ToString());
    }

    [SkippableTheory(DisplayName = "S802 probe: a write read back through RowsAsync and cancelled in the middle has run; the call reports the cancellation")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Cancelled_write_with_rows_is_reported_and_state_is_known(string engine)
    {
        var (db, rawOf, cleanup, _) = await OpenPooledAsync(engine, 2);
        var raw = rawOf();
        await using var _c = cleanup;
        await SeedAsync(raw, 20);
        var delete = new Delete(new TableRef(RunItem.Table), new Where([new Compare(CompareOp.GreaterOrEqual, new ColumnRef("id"), new Param(0, 1))]),
            new Returning([new ColumnRef("id")]));
        using var cts = new CancellationTokenSource();
        var seen = 0;
        var outcome = "no exception";
        try
        {
            await db.RowsAsync(delete, r =>
            {
                if (++seen == 2) cts.Cancel();
                return r.GetInt64(0);
            }, cts.Token);
        }
        catch (Exception e) { outcome = e.GetType().Name; }
        var left = await Within(CountAsync(raw), 10, "count after the cancelled write");
        Say($"{engine}: delete-returning of 20 rows cancelled after row 2: call raised {outcome}; rows left in the table: {left} (a delete committed on the engine before the client stopped reading is not undone)");
        // The writer gate and the pool are free.
        Assert.Equal(0, await Within(db.ExecuteAsync(RunTrees.Delete("nobody")), 10, "write after the cancelled write"));
        await db.DisposeAsync();
        File.AppendAllText(Path.Combine(Path.GetTempPath(), "s802-probe.txt"), _report.ToString());
    }

    [SkippableTheory(DisplayName = "S802 probe: allocations of one call on a warm context, by form")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Allocation_per_call(string engine)
    {
        var (db, rawOf, cleanup, _) = await OpenPooledAsync(engine, 3);
        var raw = rawOf();
        await using var _c = cleanup;
        await SeedAsync(raw, 5);
        var count = new Select([new Call(Fn.Count, [new Star()])], new TableRef(RunItem.Table));
        var compiled = StatementCompiler.Compile(count, db.Provider, StatementKind.Read);
        for (var i = 0; i < 50; i++)
        {
            await db.ScalarAsync<long>(count);
            await db.ScalarAsync<long>(compiled);
        }
        long Measure(Func<Task> call)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            call().GetAwaiter().GetResult();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        long node = 0, stamped = 0;
        for (var i = 0; i < 200; i++)
        {
            node += Measure(() => db.ScalarAsync<long>(count));
            stamped += Measure(() => db.ScalarAsync<long>(compiled));
        }
        Say($"{engine}: ScalarAsync bytes allocated on the calling thread per call: node form {node / 200}, statement form {stamped / 200} (driver included)");
        await db.DisposeAsync();
        File.AppendAllText(Path.Combine(Path.GetTempPath(), "s802-probe.txt"), _report.ToString());
    }
}
