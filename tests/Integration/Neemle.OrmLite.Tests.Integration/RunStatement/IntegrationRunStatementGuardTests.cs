using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

/// <summary>A node of another assembly whose Children() hides the statement its Accept writes.</summary>
public sealed record HiddenTextNode : Node
{
    public override IReadOnlyList<Node> Children() => [];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(new RawSql(null, "1; CREATE TABLE rs_made (i integer)"));
}

/// <summary>The same through the public Leaf base.</summary>
public sealed record HiddenTextLeaf : Neemle.OrmLite.Nodes.Leaf
{
    public override void Accept(INodeVisitor visitor) => visitor.Visit(new RawSql(null, "1; CREATE TABLE rs_made (i integer)"));
}

/// <summary>
/// ORML-290 AC2 and CX4 on real SQLite and PostgreSQL: what the serializer would write into the text without quoting is
/// refused before a command is made, so no table is created and no lock is taken, in the Node form and in the form of the
/// Statement the compiler wrote from the same tree; a node of the provider's own assembly or of any other, and a node that
/// is not a data node wherever it stands in the tree, are refused by name.
/// </summary>
public sealed class IntegrationRunStatementGuardTests
{
    private const string Stacked = "x; CREATE TABLE rs_made (i integer); --";

    private static Node Deleting(Node right) => new Delete(
        new TableRef(RunItem.Table), new Where([new Compare(CompareOp.Equal, new ColumnRef("name"), right)]));

    private static Node Selecting(Node column) => new Select([column], new TableRef(RunItem.Table));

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

    private static async Task AssertNothingRanAsync(RunDatabase run, long rows)
    {
        Assert.Empty(run.Sink.Statements);
        Assert.False(await MadeAsync(run), "rs_made was created");
        Assert.Equal(rows, await run.CountAsync());
    }

    private static void RefusedEverywhere(RunDatabase run, UnitOfWork unit, Node tree, string expected)
    {
        foreach (var error in new[]
        {
            Assert.Throws<ArgumentException>(() => { _ = run.Db.ExecuteAsync(tree); }),
            Assert.Throws<ArgumentException>(() => { _ = run.Db.ScalarAsync<long>(tree); }),
            Assert.Throws<ArgumentException>(() => { _ = run.Db.RowsAsync(tree, r => r.GetInt64(0)); }),
            Assert.Throws<ArgumentException>(() => { _ = unit.ExecuteAsync(tree); }),
            Assert.Throws<ArgumentException>(() => { _ = unit.ScalarAsync<long>(tree); }),
            Assert.Throws<ArgumentException>(() => { _ = unit.RowsAsync(tree, r => r.GetInt64(0)); }),
        }.Where((_, i) => tree is Delete || i % 3 != 0))
            Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    private static void NotVouchedEverywhere(RunDatabase run, UnitOfWork unit, Statement statement)
    {
        Assert.Throws<ArgumentException>(() => { _ = run.Db.ExecuteAsync(statement); });
        Assert.Throws<ArgumentException>(() => { _ = run.Db.ScalarAsync<long>(statement); });
        Assert.Throws<ArgumentException>(() => { _ = run.Db.RowsAsync(statement, r => r.GetInt64(0)); });
        Assert.Throws<ArgumentException>(() => { _ = unit.ExecuteAsync(statement); });
        Assert.Throws<ArgumentException>(() => { _ = unit.ScalarAsync<long>(statement); });
        Assert.Throws<ArgumentException>(() => { _ = unit.RowsAsync(statement, r => r.GetInt64(0)); });
    }

    [SkippableTheory(DisplayName = "ORML-290 AC2 a parameter name that is not a plain name is refused in a node and in the statement the compiler wrote, and no table is created")]
    [InlineData("sqlite", "Param")]
    [InlineData("sqlite", "NamedParam")]
    [InlineData("postgres", "Param")]
    [InlineData("postgres", "NamedParam")]
    public async Task A_parameter_name_that_is_not_plain_runs_nothing(string engine, string carrier)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
        {

            foreach (var name in new[] { Stacked, "a b", "1a", "", "a'b", "a\nb" })
            {
                var tree = Deleting(carrier == "Param" ? new Param(0, "a", name) : new NamedParam(name, "a"));

                RefusedEverywhere(run, unit, tree, carrier + (carrier == "Param" ? ".Alias" : ".Parameter") + " is not a plain name");
                NotVouchedEverywhere(run, unit, StatementCompiler.Compile(tree, run.Provider, StatementKind.Write));
            }
        }

        await AssertNothingRanAsync(run, 1);
    }

    [SkippableTheory(DisplayName = "ORML-290 AC2 a plain parameter name runs on the engine (positive control)")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_plain_parameter_name_runs(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "b", 1, null), (3, "c", 1, null));

        Assert.Equal(1, await run.Db.ExecuteAsync(Deleting(new Param(0, "a", "ins0"))));
        Assert.Equal(1, await run.Db.ExecuteAsync(Deleting(new NamedParam("key_1", "b"))));
        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
        {
            Assert.Equal(1, await unit.ExecuteAsync(StatementCompiler.Compile(Deleting(new Param(0, "c", "p1")), run.Provider, StatementKind.Write)));
            await unit.CommitAsync();
        }

        Assert.Equal(0, await run.CountAsync());
    }

    [SkippableTheory(DisplayName = "ORML-382 AC1 a null NodeList or required Node slot is refused by owner and member, in a node and in the compiler, and nothing runs")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_null_required_slot_runs_nothing(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
        {
            var write = Deleting(new StringLit("a"));
            var trees = new (Node Tree, string Member)[]
            {
                (new Select(null!), "Select.Columns"),
                (new Select([new Where(null!)], new TableRef(RunItem.Table)), "Where.Terms"),
                (new Select([new CaseWhen(null!, new IntLit(1)), write]), "CaseWhen.Condition"),
                (new Select([new CaseWhen(new BoolLit(true), null!), write]), "CaseWhen.Result"),
            };

            foreach (var (tree, member) in trees)
            {
                foreach (var error in new[]
                {
                    Assert.Throws<ArgumentException>(() => { _ = run.Db.ExecuteAsync(tree); }),
                    Assert.Throws<ArgumentException>(() => { _ = run.Db.ScalarAsync<long>(tree); }),
                    Assert.Throws<ArgumentException>(() => { _ = run.Db.RowsAsync(tree, r => r.GetInt64(0)); }),
                    Assert.Throws<ArgumentException>(() => { _ = unit.ExecuteAsync(tree); }),
                    Assert.Throws<ArgumentException>(() => { _ = unit.ScalarAsync<long>(tree); }),
                    Assert.Throws<ArgumentException>(() => { _ = unit.RowsAsync(tree, r => r.GetInt64(0)); }),
                })
                {
                    Assert.Equal("statement", error.ParamName);
                    Assert.Contains(member, error.Message, StringComparison.Ordinal);
                }

                Assert.Equal("tree", Assert.Throws<ArgumentException>(
                    () => StatementCompiler.Compile(tree, run.Provider, StatementKind.Read)).ParamName);
            }
        }

        await AssertNothingRanAsync(run, 1);
    }

    [SkippableTheory(DisplayName = "ORML-290 AC2 a node of another assembly that hides what it writes is refused where it stands, in a node and in a compiled statement, and nothing runs")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_foreign_node_runs_nothing(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
        {
            Node[] trees =
            [
                Deleting(new HiddenTextNode()), Deleting(new HiddenTextLeaf()), Selecting(new HiddenTextNode()),
                Selecting(new Group(new HiddenTextLeaf())), new HiddenTextNode(),
            ];

            foreach (var tree in trees)
            {
                RefusedEverywhere(run, unit, tree, "is defined outside the OrmLite runtime; a typed statement runs library nodes only");
                var compiled = StatementCompiler.Compile(tree, run.Provider, tree is Delete ? StatementKind.Write : StatementKind.Read);
                Assert.Contains("CREATE TABLE rs_made", compiled.Text, StringComparison.Ordinal);
                NotVouchedEverywhere(run, unit, compiled);
            }
        }

        await AssertNothingRanAsync(run, 1);
    }

    [SkippableTheory(DisplayName = "ORML-290 AC2 a node of the provider's own assembly is refused by name wherever it stands, and no table is created")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_provider_node_runs_nothing(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
        {
            Node[] trees = engine == "sqlite"
                ?
                [
                    Selecting(new SqliteStored("1; CREATE TABLE rs_made (i integer)")),
                    Selecting(new SqlitePragma("writable_schema", Value: "1; CREATE TABLE rs_made (i integer)")),
                    Deleting(new SqliteStored("1; CREATE TABLE rs_made (i integer)")),
                ]
                :
                [
                    Selecting(new PgDataLiteral("1; CREATE TABLE rs_made (i integer)")),
                    Selecting(new PgName("a; CREATE TABLE rs_made (i integer)")),
                    Selecting(new PgCast(new IntLit(1), "integer; CREATE TABLE rs_made (i integer)")),
                    Selecting(new PgCall("now(); CREATE TABLE rs_made (i integer); --", [])),
                    Selecting(new PgRelation("rs_items; CREATE TABLE rs_made (i integer)")),
                    Deleting(new PgDataLiteral("1; CREATE TABLE rs_made (i integer)")),
                ];

            foreach (var tree in trees)
            {
                RefusedEverywhere(run, unit, tree, "is defined outside the OrmLite runtime; a typed statement runs library nodes only");
                NotVouchedEverywhere(run, unit, StatementCompiler.Compile(tree, run.Provider, tree is Delete ? StatementKind.Write : StatementKind.Read));
            }
        }

        await AssertNothingRanAsync(run, 1);
    }

    [SkippableTheory(DisplayName = "ORML-290 AC2 a schema node anywhere in the tree is refused by name, in a node and in a compiled statement, and no table is created")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_schema_node_in_a_tree_runs_nothing(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
        {
            var create = new CreateTable("rs_made", [new ColumnDef("i", new TypeRef(ColumnType.Int32))]);

            RefusedEverywhere(run, unit, Deleting(new Group(create)), "CreateTable is not a data node");
            RefusedEverywhere(run, unit, Selecting(new Group(new DropTable(RunItem.Table))), "DropTable is not a data node");
            NotVouchedEverywhere(run, unit, StatementCompiler.Compile(Deleting(new Group(create)), run.Provider, StatementKind.Write));
        }

        await AssertNothingRanAsync(run, 1);
    }

    [SkippableFact(DisplayName = "ORML-290 AC2 a session lock inside a where is refused by name, in a node and in a compiled statement, and no advisory lock is held afterwards")]
    public async Task A_session_lock_in_a_tree_takes_no_lock()
    {
        await using var run = await RunDatabase.OpenAsync("postgres");
        await run.SeedAsync((1, "a", 1, null));
        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
        {
            Node[] trees =
            [
                Deleting(new Group(new SessionLock(SessionLockOp.Wait, new Param(0, 42L, "k")))),
                Deleting(new Group(new SessionLock(SessionLockOp.TryAcquire, new IntLit(42)))),
                Deleting(new InSubquery(new ColumnRef("id"), new Select([new SessionLock(SessionLockOp.Wait, new IntLit(42))]))),
            ];

            foreach (var tree in trees)
            {
                RefusedEverywhere(run, unit, tree, "SessionLock is not a data node");
                NotVouchedEverywhere(run, unit, StatementCompiler.Compile(tree, run.Provider, StatementKind.Write));
            }
            await unit.CommitAsync();
        }

        await AssertNothingRanAsync(run, 1);
        await using var connection = run.Raw();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' "
            + "AND database = (SELECT oid FROM pg_database WHERE datname = current_database())";
        Assert.Equal(0L, Convert.ToInt64(await command.ExecuteScalarAsync()));
    }
}
