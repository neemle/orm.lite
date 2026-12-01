using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

/// <summary>
/// ORML-290 on real SQLite and PostgreSQL: a typed statement runs on a context and inside a unit of work, as a Node and
/// as a Statement the library compiled, changes what it says it changes and returns what the engine answers. The table
/// is made by hand; every test gets its own database.
/// </summary>
public sealed class RunStatementTests
{
    private static async Task<RunDatabase> OpenAsync(string engine, bool replica = false) =>
        await RunDatabase.OpenAsync(engine, replica);

    [SkippableTheory(DisplayName = "ORML-290 AC5 on the context a delete by predicate and an update persist and count their rows, as a node and as the statement of a Query")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Delete_and_update_persist_on_the_context(string engine)
    {
        await using var run = await OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "a", 1, null), (3, "b", 1, null), (4, "c", 1, null), (5, "c", 1, null), (6, "d", 1, null));

        Assert.Equal(2, await run.Db.ExecuteAsync(RunTrees.Update("a", 9)));
        Assert.Equal(2, await run.Db.ExecuteAsync(RunTrees.Delete("c")));
        Assert.Equal(2, await run.CountAsync("rank = 9"));
        Assert.Equal(4, await run.CountAsync());

        var purge = RunItem.Query(run.Db).Where(i => i.Name == "b").CompilePurge();
        var update = RunItem.Query(run.Db).Where(i => i.Name == "d").Set(i => i.Rank, 3).CompileUpdate();
        var delete = RunItem.Query(run.Db).Where(i => i.Name == "d").CompileDelete();

        Assert.Equal(1, await run.Db.ExecuteAsync(purge));
        Assert.Equal(1, await run.Db.ExecuteAsync(update));
        Assert.Equal(1, await run.CountAsync("rank = 3"));
        Assert.Equal(1, await run.Db.ExecuteAsync(delete));
        Assert.Equal(2, await run.CountAsync());
        Assert.Equal(0, await run.Db.ExecuteAsync(RunTrees.Delete("nobody")));
    }

    [SkippableTheory(DisplayName = "ORML-290 AC5 in a unit a delete by predicate and an update are undone when the unit is disposed without a commit and kept when it commits")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Delete_and_update_in_a_unit_roll_back_and_commit(string engine)
    {
        await using var run = await OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "b", 1, null), (3, "c", 1, null), (4, "d", 1, null));
        var query = RunItem.Query(run.Db);
        var update = query.Where(i => i.Name == "c").Set(i => i.Rank, 7).CompileUpdate();
        var delete = RunItem.Query(run.Db).Where(i => i.Name == "d").CompileDelete();

        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
        {
            Assert.Equal(1, await unit.ExecuteAsync(RunTrees.Delete("a")));
            Assert.Equal(1, await unit.ExecuteAsync(RunTrees.Update("b", 5)));
            Assert.Equal(1, await unit.ExecuteAsync(update));
            Assert.Equal(1, await unit.ExecuteAsync(delete));
            Assert.Equal(1, await unit.ScalarAsync<long>(RunTrees.Count("b")));
            Assert.Equal(0, await unit.ScalarAsync<long>(RunTrees.Count("a")));
        }

        Assert.Equal(4, await run.CountAsync());
        Assert.Equal(0, await run.CountAsync("rank <> 1"));

        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
        {
            Assert.Equal(1, await unit.ExecuteAsync(RunTrees.Delete("a")));
            Assert.Equal(1, await unit.ExecuteAsync(RunTrees.Update("b", 5)));
            await unit.CommitAsync();
        }

        Assert.Equal(3, await run.CountAsync());
        Assert.Equal(1, await run.CountAsync("rank = 5"));
    }

    [SkippableTheory(DisplayName = "ORML-290 AC1 ScalarAsync and RowsAsync read a count, a select and the rows a delete or an insert returns, on the context and in a unit")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Scalar_and_rows_return_what_the_engine_answers(string engine)
    {
        await using var run = await OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, "x"), (2, "a", 2, "y"), (3, "b", 3, null), (4, "c", 4, null));
        var select = RunItem.Query(run.Db).Where(i => i.Name == "a").CompileSelect();

        Assert.Equal(2L, await run.Db.ScalarAsync<long>(RunTrees.Count("a")));
        Assert.Equal(2, await run.Db.ScalarAsync<int>(RunTrees.Count("a")));
        Assert.Equal("a", await run.Db.ScalarAsync<string>(new Select([new ColumnRef("name")], new TableRef(RunItem.Table),
            new Where([new Compare(CompareOp.Equal, new ColumnRef("id"), new Param(0, 1L))]))));
        Assert.Null(await run.Db.ScalarAsync<string?>(new Select([new ColumnRef("code")], new TableRef(RunItem.Table),
            new Where([new Compare(CompareOp.Equal, new ColumnRef("id"), new Param(0, 3L))]))));
        Assert.Equal(0, await run.Db.ScalarAsync<int>(new Select([new ColumnRef("rank")], new TableRef(RunItem.Table),
            new Where([new Compare(CompareOp.Equal, new ColumnRef("id"), new Param(0, 99L))]))));
        var aliased = new Select([new ColumnRef("id", new TableRef("o"), Bare: true)], new TableRef(RunItem.Table, "o"),
            new Where([new Compare(CompareOp.Equal, new ColumnRef("name", new TableRef("o"), Bare: true), new Param(0, "a"))]));
        Assert.Equal([1L, 2L], (await run.Db.RowsAsync(aliased, r => r.GetInt64(0))).Order());
        Assert.Equal([1L, 2L], (await run.Db.RowsAsync(RunTrees.Select("a"), RunItem.Map)).Select(r => r.Id));
        Assert.Equal([1L, 2L], (await run.Db.RowsAsync(select, RunItem.Map)).Select(r => r.Id));
        Assert.Equal(["x", "y"], (await run.Db.RowsAsync(select, RunItem.Map)).Select(r => r.Code));

        var returned = await run.Db.RowsAsync(RunTrees.DeleteReturning("c"), r => (r.GetInt64(0), r.GetString(1)));
        Assert.Equal([(4L, "c")], returned);
        Assert.Equal(10L, await run.Db.ScalarAsync<long>(RunTrees.InsertReturning(10, "n")));
        Assert.Equal(11L, (await run.Db.RowsAsync(RunTrees.InsertReturning(11, "n"), r => r.GetInt64(0))).Single());
        Assert.Equal(3, await run.CountAsync("id IN (1, 2, 3)"));
        Assert.Equal(2, await run.CountAsync("id IN (10, 11)"));

        await using var unit = await UnitOfWork.BeginAsync(run.Db);
        Assert.Equal(2L, await unit.ScalarAsync<long>(RunTrees.Count("a")));
        Assert.Equal([1L, 2L], (await unit.RowsAsync(select, RunItem.Map)).Select(r => r.Id));
        Assert.Equal([(3L, "b")], await unit.RowsAsync(RunTrees.DeleteReturning("b"), r => (r.GetInt64(0), r.GetString(1))));
        Assert.Equal(12L, await unit.ScalarAsync<long>(RunTrees.InsertReturning(12, "n")));
    }

    [SkippableTheory(DisplayName = "ORML-292 a duplicate key through ExecuteAsync is a ConstraintViolationException of kind Unique, on the context and in a unit")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_duplicate_key_is_translated(string engine)
    {
        await using var run = await OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, "dup"));

        var onContext = await Assert.ThrowsAsync<ConstraintViolationException>(() => run.Db.ExecuteAsync(RunTrees.Insert(2, "b", "dup")));
        var compiled = StatementCompiler.Compile(RunTrees.Insert(3, "b", "dup"), run.Provider, StatementKind.Write);
        var viaStatement = await Assert.ThrowsAsync<ConstraintViolationException>(() => run.Db.ExecuteAsync(compiled));
        // The engine aborts a transaction after a failed statement, so each failure needs a unit of its own.
        ConstraintViolationException inUnit;
        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
            inUnit = await Assert.ThrowsAsync<ConstraintViolationException>(() => unit.ExecuteAsync(RunTrees.Insert(4, "b", "dup")));
        ConstraintViolationException inUnitRows;
        await using (var second = await UnitOfWork.BeginAsync(run.Db))
            inUnitRows = await Assert.ThrowsAsync<ConstraintViolationException>(
                () => second.RowsAsync(RunTrees.InsertReturning(1, "b"), r => r.GetInt64(0)));

        Assert.All([onContext, viaStatement, inUnit, inUnitRows], e => Assert.Equal(ConstraintViolationKind.Unique, e.Kind));
        Assert.Equal(1, await run.CountAsync());
    }

    [SkippableTheory(DisplayName = "ORML-290 AC3 under a DbLane the statement takes that lane's lease and gives it back")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_statement_runs_under_the_current_lane(string engine)
    {
        await using var run = await OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));

        using (var lane = DbLane.Enter(DbLaneKind.Request))
        {
            Assert.Equal(1, await run.Db.ExecuteAsync(RunTrees.Update("a", 2)));
            Assert.Equal(1, lane.PeakLeases);
            Assert.Equal(0, lane.HeldLeases);
            Assert.Equal(2L, await run.Db.ScalarAsync<long>(new Select([new ColumnRef("rank")], new TableRef(RunItem.Table))));
            Assert.Equal(1, await run.Db.ExecuteAsync(StatementCompiler.Compile(RunTrees.Delete("a"), run.Provider, StatementKind.Write)));
            Assert.Equal(0, lane.HeldLeases);
        }
    }

    [SkippableTheory(DisplayName = "ORML-290 AC3 the diagnostics sink receives a Write and a Read event of the statement, with a secret-shaped value redacted")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_sink_sees_the_statement_with_secrets_redacted(string engine)
    {
        await using var run = await OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        var secret = "Bearer abcdefghijklmnopqrstuvwxyz0123456789";
        var update = new Update(new TableRef(RunItem.Table), [new Assignment(new ColumnRef("code"), new Param(0, secret))],
            new Where([new Compare(CompareOp.Equal, new ColumnRef("name"), new Param(1, "a"))]));

        await run.Db.ExecuteAsync(update);
        await run.Db.ScalarAsync<long>(RunTrees.Count("a"));

        var write = Assert.Single(run.Sink.Statements, s => s.Kind == StatementKind.Write);
        var read = Assert.Single(run.Sink.Statements, s => s.Kind == StatementKind.Read);
        Assert.Equal(1, write.RowsAffected);
        Assert.StartsWith("UPDATE", write.Text, StringComparison.Ordinal);
        Assert.Contains(write.Parameters!, p => p.Value == "[redacted]");
        Assert.Contains(write.Parameters!, p => p.Value == "a");
        Assert.DoesNotContain(run.Sink.Statements.SelectMany(s => s.Parameters ?? []), p => p.Value!.Contains("abcdef", StringComparison.Ordinal));
        Assert.StartsWith("SELECT", read.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Null(write.Error);
    }

    [SkippableTheory(DisplayName = "ORML-290 AC3 a cancelled token raises OperationCanceledException, changes no row and leaves the unit usable")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_cancelled_token_runs_nothing(string engine)
    {
        await using var run = await OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "b", 1, null));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var compiled = StatementCompiler.Compile(RunTrees.Delete("a"), run.Provider, StatementKind.Write);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.Db.ExecuteAsync(RunTrees.Delete("a"), cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.Db.ExecuteAsync(compiled, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.Db.ScalarAsync<long>(RunTrees.Count("a"), cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.Db.RowsAsync(RunTrees.Select("a"), RunItem.Map, cancelled.Token));
        Assert.Equal(2, await run.CountAsync());

        await using var unit = await UnitOfWork.BeginAsync(run.Db);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unit.ExecuteAsync(RunTrees.Delete("a"), cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unit.RowsAsync(RunTrees.Select("a"), RunItem.Map, cancelled.Token));
        Assert.Equal(1, await unit.ExecuteAsync(RunTrees.Delete("b")));
        await unit.CommitAsync();
        Assert.Equal(1, await run.CountAsync());
    }

    [SkippableTheory(DisplayName = "ORML-290 AC2 on a real context verbatim text, a schema statement, a hand-built Statement and another provider's statement are refused and change nothing")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Refusals_on_a_real_context(string engine)
    {
        await using var run = await OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        var statements = new List<Statement>
        {
            new("DELETE FROM rs_items", [], StatementKind.Write),
            StatementCompiler.Compile(RunTrees.Delete("a"), run.OtherProvider, StatementKind.Write),
            StatementCompiler.Compile(new RawSql(null, "DELETE FROM rs_items"), run.Provider, StatementKind.Write),
            StatementCompiler.Compile(RunTrees.Delete("a"), run.Provider, StatementKind.Write) with { Text = "DELETE FROM rs_items" },
        };
        var nodes = new List<Node>
        {
            new RawSql(null, "DELETE FROM rs_items"),
            new DropTable(RunItem.Table),
            new Delete(new TableRef(RunItem.Table), new Where([new RawSql(null, "1 = 1")])),
            new Delete(new TableRef(RunItem.Table), new Where([new Compare(CompareOp.Equal, new ColumnRef("name"), new BareLit("name or 1 = 1"))])),
            RunTrees.Select("a"),
        };
        var reads = new List<Node>
        {
            new Select([new ColumnRef("id")], new TableRef("rs_items x", Bare: true)),
            new Select([new ColumnRef("id x", Bare: true)], new TableRef(RunItem.Table)),
            new Select([new ColumnRef("id")], new TableRef(RunItem.Table, "o p")),
            new Select([new AliasRef("o; p")], new TableRef(RunItem.Table)),
        };
        await using var unit = await UnitOfWork.BeginAsync(run.Db);

        foreach (var statement in statements)
        {
            Assert.Throws<ArgumentException>(() => { _ = run.Db.ExecuteAsync(statement); });
            Assert.Throws<ArgumentException>(() => { _ = unit.ExecuteAsync(statement); });
        }
        foreach (var node in nodes)
        {
            Assert.Throws<ArgumentException>(() => { _ = run.Db.ExecuteAsync(node); });
            Assert.Throws<ArgumentException>(() => { _ = unit.ExecuteAsync(node); });
        }
        foreach (var node in reads)
        {
            Assert.Throws<ArgumentException>(() => { _ = run.Db.RowsAsync(node, r => r.GetInt64(0)); });
            Assert.Throws<ArgumentException>(() => { _ = unit.ScalarAsync<long>(node); });
        }

        Assert.Equal(1, await run.CountAsync());
        Assert.Empty(run.Sink.Statements);
    }

    [SkippableTheory(DisplayName = "ORML-290 AC3 a unit of work that has committed refuses every member, and the statement of a Query is scalar-readable on the context and in a unit")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_committed_unit_refuses_and_a_compiled_scalar_runs(string engine)
    {
        await using var run = await OpenAsync(engine);
        await run.SeedAsync((1, "a", 3, null), (2, "b", 5, null));
        var rank = RunItem.Query(run.Db).Where(i => i.Name == "b").CompileScalar(i => i.Rank);
        var select = StatementCompiler.Compile(RunTrees.Select("a"), run.Provider, StatementKind.Read);

        Assert.Equal(5, await run.Db.ScalarAsync<int>(rank));
        Assert.Throws<ArgumentException>(() => { _ = run.Db.ExecuteAsync(select); });
        await using var unit = await UnitOfWork.BeginAsync(run.Db);
        Assert.Equal(5, await unit.ScalarAsync<int>(rank));
        Assert.Throws<ArgumentException>(() => { _ = unit.ExecuteAsync(RunTrees.Select("a")); });
        await unit.CommitAsync();

        Assert.Throws<InvalidOperationException>(() => { _ = unit.ExecuteAsync(RunTrees.Delete("a")); });
        Assert.Throws<InvalidOperationException>(() => { _ = unit.ScalarAsync<int>(rank); });
        Assert.Throws<InvalidOperationException>(() => { _ = unit.RowsAsync(select, RunItem.Map); });
        Assert.Equal(2, await run.CountAsync());
    }

    [SkippableFact(DisplayName = "ORML-290 AC4 a lock with NOWAIT is refused on SQLite before any command and accepted on PostgreSQL")]
    public async Task A_missing_capability_is_refused_before_a_command()
    {
        var locking = new Select([new ColumnRef("id")], new TableRef(RunItem.Table), Lock: new RowLock(RowLockStrength.Update, LockWait.NoWait));
        await using (var run = await OpenAsync("sqlite"))
        {
            await run.SeedAsync((1, "a", 1, null));

            var refusal = Assert.Throws<CapabilityNotSupportedException>(() => { _ = run.Db.RowsAsync(locking, r => r.GetInt64(0)); });
            await using var unit = await UnitOfWork.BeginAsync(run.Db);
            Assert.Throws<CapabilityNotSupportedException>(() => { _ = unit.ScalarAsync<long>(locking); });

            Assert.Equal(Capability.RowLockWait, refusal.Capability);
            Assert.Empty(run.Sink.Statements);
        }
        await using var pg = await OpenAsync("postgres");
        await pg.SeedAsync((1, "a", 1, null));

        Assert.Equal([1L], await pg.Db.RowsAsync(locking, r => r.GetInt64(0)));
    }

    [SkippableFact(DisplayName = "ORML-290 AC3 a context from ForReads reads on the replica and refuses a write before any connection; the primary is untouched")]
    public async Task A_replica_context_reads_and_refuses_writes()
    {
        await using var run = await OpenAsync("postgres", replica: true);
        await run.SeedAsync((1, "primary", 1, null));
        await PostgresServer.ExecAsync(run.Replica!, "INSERT INTO rs_items VALUES (2, 'replica', 1, NULL)");
        var reads = run.Db.ForReads();
        var count = RunTrees.Count("replica");

        Assert.Equal(1L, await reads.ScalarAsync<long>(count));
        Assert.Equal(0L, await run.Db.ScalarAsync<long>(count));
        Assert.Equal([2L], (await reads.RowsAsync(RunTrees.Select("replica"), RunItem.Map)).Select(r => r.Id));
        var before = run.Sink.Statements.Count;

        Assert.Throws<InvalidOperationException>(() => { _ = reads.ExecuteAsync(RunTrees.Delete("replica")); });
        Assert.Throws<InvalidOperationException>(() => { _ = reads.ExecuteAsync(StatementCompiler.Compile(RunTrees.Delete("replica"), run.Provider, StatementKind.Write)); });
        Assert.Throws<InvalidOperationException>(() => { _ = reads.RowsAsync(RunTrees.DeleteReturning("replica"), r => r.GetInt64(0)); });
        Assert.Throws<InvalidOperationException>(() => { _ = reads.ScalarAsync<long>(RunTrees.InsertReturning(3, "x")); });

        Assert.Equal(before, run.Sink.Statements.Count);
        Assert.Equal(1L, await run.CountAsync(database: run.Replica!, where: "name = 'replica'"));
        Assert.Equal(1L, await run.CountAsync());
    }

    [SkippableFact(DisplayName = "ORML-290 AC1 a statement compiled for SQLite runs on SQLite, one compiled for PostgreSQL on PostgreSQL, and neither on the other engine")]
    public async Task A_statement_runs_only_on_its_own_provider()
    {
        var sqliteStatement = StatementCompiler.Compile(RunTrees.Delete("a"), SqliteProvider.Instance, StatementKind.Write);
        var pgStatement = StatementCompiler.Compile(RunTrees.Delete("a"), PostgresProvider.Instance, StatementKind.Write);
        await using var lite = await OpenAsync("sqlite");
        await lite.SeedAsync((1, "a", 1, null));

        Assert.Throws<ArgumentException>(() => { _ = lite.Db.ExecuteAsync(pgStatement); });
        Assert.Equal(1, await lite.Db.ExecuteAsync(sqliteStatement));

        await using var pg = await OpenAsync("postgres");
        await pg.SeedAsync((1, "a", 1, null));

        Assert.Throws<ArgumentException>(() => { _ = pg.Db.ExecuteAsync(sqliteStatement); });
        Assert.Equal(1, await pg.Db.ExecuteAsync(pgStatement));
    }
}
