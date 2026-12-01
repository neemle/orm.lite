using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

/// <summary>
/// ORML-290 section 803 round 1 on real engines: a keyword written bare beside Select.Joins creates nothing, a
/// data-modifying common table under a Select runs as the write it is (an INSERT ... RETURNING through RowsAsync reads
/// a constraint violation as one, a DELETE is refused on a context from ForReads and runs in the primary), a row lock
/// stays on the primary, and a token cancelled while rows are being mapped stops the next row.
/// </summary>
public sealed class RunStatementSlotTests
{
    private static async Task<bool> MadeAsync(RunDatabase run)
    {
        await using var connection = run.Raw();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = run.Engine == "sqlite"
            ? "SELECT count(*) FROM sqlite_master WHERE name = 'rs_made'"
            : "SELECT count(*) FROM information_schema.tables WHERE table_name = 'rs_made'";
        return Convert.ToInt64(await command.ExecuteScalarAsync()) != 0;
    }

    private static Select Cte(Node modifying) => new(
        [new Call(Fn.Count, [new Star()])], new TableRef("d"), With: new With([new CommonTable("d", modifying)]));

    private static Delete DeleteAll() => new(new TableRef(RunItem.Table), Returning: new Returning([new ColumnRef("id")]));

    [SkippableTheory(DisplayName = "ORML-290 803 L1 a keyword beside Select.Joins is refused and creates no table, on both engines, in a node and in the compiled statement, on a context and in a unit")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_keyword_beside_joins_creates_nothing(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        var tree = new Select([new Aliased(new IntLit(1), "n")], Joins: [new AliasRef("INTO"), new TableRef("rs_made", null, true)]);
        var statement = StatementCompiler.Compile(tree, run.Provider, StatementKind.Read);
        await using var unit = await UnitOfWork.BeginAsync(run.Db);

        Assert.Throws<ArgumentException>(() => { _ = run.Db.RowsAsync(tree, r => r.GetInt64(0)); });
        Assert.Throws<ArgumentException>(() => { _ = unit.ScalarAsync<long>(tree); });
        Assert.Throws<ArgumentException>(() => { _ = run.Db.RowsAsync(statement, r => r.GetInt64(0)); });
        Assert.Throws<ArgumentException>(() => { _ = unit.ScalarAsync<long>(statement); });
        var word = Assert.Throws<ArgumentException>(() => { _ = run.Db.ScalarAsync<long>(new Select([new AliasRef("user")])); });

        Assert.Contains("reserved word", word.Message, StringComparison.Ordinal);
        Assert.Empty(run.Sink.Statements);
        Assert.False(await MadeAsync(run));
    }

    [SkippableFact(DisplayName = "ORML-290 803 L2 a data-modifying common table under a Select is a write on PostgreSQL: it deletes in the primary through ScalarAsync and is told so in the event")]
    public async Task A_modifying_common_table_is_a_write()
    {
        await using var run = await RunDatabase.OpenAsync("postgres");
        await run.SeedAsync((1, "a", 1, null), (2, "b", 1, null));

        var removed = await run.Db.ScalarAsync<long>(Cte(DeleteAll()));

        Assert.Equal(2, removed);
        Assert.Equal(0, await run.CountAsync());
        Assert.Equal(StatementKind.Write, Assert.Single(run.Sink.Statements).Kind);
    }

    [SkippableFact(DisplayName = "ORML-290 803 L2 a constraint violation of a data-modifying common table is a ConstraintViolationException, on the context and in a unit")]
    public async Task A_modifying_common_table_reads_a_constraint_violation()
    {
        await using var run = await RunDatabase.OpenAsync("postgres");
        await run.SeedAsync((1, "a", 1, "dup"));
        var duplicate = Cte(new Insert(
            new TableRef(RunItem.Table),
            [new ColumnRef("id"), new ColumnRef("name"), new ColumnRef("rank"), new ColumnRef("code")],
            [new ValuesRow([new Param(0, 2L), new Param(1, "b"), new Param(2, 1), new Param(3, "dup")])],
            Returning: new Returning([new ColumnRef("id")])));

        var onContext = await Assert.ThrowsAsync<ConstraintViolationException>(() => run.Db.ScalarAsync<long>(duplicate));
        await using var unit = await UnitOfWork.BeginAsync(run.Db);
        var inUnit = await Assert.ThrowsAsync<ConstraintViolationException>(() => unit.RowsAsync(duplicate, r => r.GetInt64(0)));

        Assert.All([onContext, inUnit], e => Assert.Equal(ConstraintViolationKind.Unique, e.Kind));
    }

    [SkippableFact(DisplayName = "ORML-290 803 L2 L5 a context from ForReads refuses a write and a lock below a read root, in a node and in the compiled statement, and runs the plain read on the replica")]
    public async Task A_replica_context_refuses_what_is_not_a_plain_read()
    {
        await using var run = await RunDatabase.OpenAsync("postgres", replica: true);
        await run.SeedAsync((1, "a", 1, null));
        var reads = run.Db.ForReads();
        var locked = new Select([new ColumnRef("id")], new TableRef(RunItem.Table), Lock: new RowLock(RowLockStrength.Update));
        var named = new Select([new NamedLock(NamedLockKind.Exclusive, new StringLit("rs"))]);
        var deleting = Cte(DeleteAll());

        foreach (var tree in new Node[] { locked, named, deleting })
        {
            var kind = tree == deleting ? StatementKind.Write : StatementKind.Read;
            var statement = StatementCompiler.Compile(tree, run.Provider, kind);
            Assert.Throws<InvalidOperationException>(() => { _ = reads.RowsAsync(tree, r => r.GetInt64(0)); });
            Assert.Throws<InvalidOperationException>(() => { _ = reads.ScalarAsync<long>(statement); });
        }
        var plain = await reads.RowsAsync(new Select([new IntLit(1)]), r => r.GetInt32(0));

        Assert.Equal(new List<int> { 1 }, plain);
        Assert.Equal(1, await run.CountAsync());
        Assert.DoesNotContain(run.Sink.Statements, s => s.Kind == StatementKind.Write);
    }

    [SkippableTheory(DisplayName = "ORML-290 803 L7 a token cancelled while the rows are mapped stops the next row, with that token, on both engines")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Cancelling_between_rows_stops_the_read(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "b", 1, null), (3, "c", 1, null));
        using var cancellation = new CancellationTokenSource();
        var mapped = 0;
        long Map(System.Data.Common.DbDataReader reader)
        {
            if (++mapped == 1) cancellation.Cancel();
            return reader.GetInt64(0);
        }
        var tree = new Select([new ColumnRef("id")], new TableRef(RunItem.Table));

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.Db.RowsAsync(tree, Map, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(1, mapped);
    }
}
