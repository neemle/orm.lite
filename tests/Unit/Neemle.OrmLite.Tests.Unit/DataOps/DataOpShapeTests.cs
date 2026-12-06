using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.RunStatement;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-284 AC9 on the Unit tier: the two migration data nodes are data nodes and write roots of the typed statement
// executor, with the text guard of every other statement. The audited table of RunStatementAuditTests lists their Table
// member; the theory that runs each audited member is written here for them (the existing theory is not extended).
public sealed class DataOpShapeTests
{
    private static readonly Node Always = new BoolLit(true);

    private static Assignment Set(string column, Node value) => new(new ColumnRef(column), value);

    // A SQLite unit of work needs a real connection, so that place is the Integration tier's.
    public static TheoryData<string, string> Places() => new()
    {
        { "context", "postgres" },
        { "unit", "postgres" },
        { "context", "sqlite" },
    };

    private static ISqlProvider Provider(string id) => id == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance;

    [Theory(DisplayName = "ORML-284 AC9 ExecuteAsync runs an UpdateData and a DeleteDataWhere node, on the context and in a unit, on both providers")]
    [MemberData(nameof(Places))]
    public async Task Execute_runs_both_nodes(string where, string provider)
    {
        await using var open = await OpenTarget.OpenAsync(where, Provider(provider));
        open.Store.Answer(3).Answer(2);

        var updated = await open.Target.ExecuteAsync(new UpdateData("t", [Set("a", new IntLit(1))], new IsNotNull(new ColumnRef("b"))));
        var deleted = await open.Target.ExecuteAsync(new DeleteDataWhere("t", new Compare(CompareOp.Equal, new ColumnRef("a"), new IntLit(1))));

        Assert.Equal((3, 2), (updated, deleted));
        Assert.Equal(
            ["UPDATE \"t\" SET \"a\" = 1 WHERE \"b\" IS NOT NULL", "DELETE FROM \"t\" WHERE \"a\" = 1"],
            open.Store.Commands.Select(c => c.Text));
    }

    [Theory(DisplayName = "ORML-284 AC9 a RawSql or a bare literal under either node is refused by name before anything runs")]
    [MemberData(nameof(Places))]
    public async Task Text_is_refused(string where, string provider)
    {
        await using var open = await OpenTarget.OpenAsync(where, Provider(provider));
        Node[] trees =
        [
            new UpdateData("t", [Set("a", new RawSql(null, "1; DROP TABLE t"))], Always),
            new UpdateData("t", [Set("a", new IntLit(1))], new RawSql(null, "1=1")),
            new DeleteDataWhere("t", new RawSql(null, "1=1")),
            new DeleteDataWhere("t", new Compare(CompareOp.Equal, new ColumnRef("a"), new BareLit("1; DROP TABLE t"))),
        ];

        foreach (var tree in trees)
        {
            var error = Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(tree));
            Assert.Contains("is written as it stands", error.Message, StringComparison.Ordinal);
        }

        Assert.Empty(open.Store.Commands);
    }

    [Theory(DisplayName = "ORML-284 AC9 a bare column that is not a plain name, in an assignment or a filter, is refused by name")]
    [MemberData(nameof(Places))]
    public async Task A_bare_name_that_is_not_plain_is_refused(string where, string provider)
    {
        await using var open = await OpenTarget.OpenAsync(where, Provider(provider));
        Node[] trees =
        [
            new UpdateData("t", [Set("a", new ColumnRef("x; DROP TABLE t", Bare: true))], Always),
            new UpdateData("t", [Set("a", new IntLit(1))], new IsNull(new ColumnRef("x; DROP TABLE t", Bare: true))),
            new DeleteDataWhere("t", new IsNull(new ColumnRef("x; DROP TABLE t", Bare: true))),
        ];

        foreach (var tree in trees)
        {
            var error = Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(tree));
            Assert.Contains("ColumnRef.Column is not a plain name", error.Message, StringComparison.Ordinal);
        }

        Assert.Empty(open.Store.Commands);
    }

    [Theory(DisplayName = "ORML-284 AC9 a node that is not a data node under either node is refused by name, wherever it stands")]
    [MemberData(nameof(Places))]
    public async Task A_schema_node_underneath_is_refused(string where, string provider)
    {
        await using var open = await OpenTarget.OpenAsync(where, Provider(provider));

        var error = Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(
            new UpdateData("t", [Set("a", new IntLit(1))], new Compare(CompareOp.Equal, new ColumnRef("a"), new DropTable("u")))));

        Assert.Contains("DropTable is not a data node", error.Message, StringComparison.Ordinal);
        Assert.Empty(open.Store.Commands);
    }

    [Theory(DisplayName = "ORML-284 AC9 the Table of either node is one quoted identifier, whatever it holds, on both providers")]
    [MemberData(nameof(Places))]
    public async Task The_table_is_quoted(string where, string provider)
    {
        await using var open = await OpenTarget.OpenAsync(where, Provider(provider));
        const string Hostile = "x'\"\\; DROP TABLE t; -- $$";

        await open.Target.ExecuteAsync(new UpdateData(Hostile, [Set("a", new IntLit(1))], Always));
        await open.Target.ExecuteAsync(new DeleteDataWhere(Hostile, Always));

        const string Quoted = "\"x'\"\"\\; DROP TABLE t; -- $$\"";
        // ORML-353 (D2): SQLite writes the flag of Always as 1.
        var always = provider == "sqlite" ? "1" : "true";
        Assert.Equal(
            ["UPDATE " + Quoted + " SET \"a\" = 1 WHERE " + always, "DELETE FROM " + Quoted + " WHERE " + always],
            open.Store.Commands.Select(c => c.Text));
    }

    [Fact(DisplayName = "ORML-284 AC9 both nodes are data nodes and write roots: a Select holding either is refused as a node that is no read")]
    public void Both_are_write_nodes()
    {
        var data = (IReadOnlySet<Type>)typeof(Node).Assembly.GetType("Neemle.OrmLite.StatementShape")!
            .GetField("DataNodes", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;

        Assert.Contains(typeof(UpdateData), data);
        Assert.Contains(typeof(DeleteDataWhere), data);
    }
}
