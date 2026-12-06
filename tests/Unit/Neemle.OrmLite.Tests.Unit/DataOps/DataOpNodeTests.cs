using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-284 S1 on the Unit tier: the two migration data nodes and the text each provider writes for them. The predicate is a
// required slot of the node, so a node with no filter cannot be built; everything is typed, so a name is one quoted
// identifier and hostile text is one quoted literal. No engine runs here; the Integration tier runs the same shapes.
public sealed class DataOpNodeTests
{
    private static readonly ColumnRef A = new("a");

    private static readonly Node One = new BoolLit(true);

    private static Assignment Set(string column, Node value) => new(new ColumnRef(column), value);

    private static string Pg(Node node) => Compile(node, PostgresProvider.Instance);

    private static string Lite(Node node) => Compile(node, SqliteProvider.Instance);

    private static string Compile(Node node, ISqlProvider provider) => Assert.Single(DdlCompiler.Compile(node, provider)).Text;

    [Fact(DisplayName = "ORML-284 AC1 an UpdateData holds its assignments in order and its filter, and exposes them as children")]
    public void UpdateData_children()
    {
        var first = Set("a", new IntLit(1));
        var second = Set("b", new StringLit("x"));
        var where = new Compare(CompareOp.Equal, A, new IntLit(2));

        var node = new UpdateData("t", [first, second], where);

        Assert.Equal<Node>([first, second, where], node.Children().ToList());
        Assert.Equal(new UpdateData("t", [first, second], where), node);
        Assert.NotEqual(new UpdateData("t", [second, first], where), node);
    }

    [Fact(DisplayName = "ORML-284 AC2 a DeleteDataWhere holds its table and its filter, and the filter is its only child")]
    public void DeleteDataWhere_children()
    {
        var where = new Compare(CompareOp.Equal, A, new IntLit(2));

        var node = new DeleteDataWhere("t", where);

        Assert.Equal<Node>([where], node.Children().ToList());
        Assert.Equal(new DeleteDataWhere("t", where), node);
        Assert.NotEqual(new DeleteDataWhere("u", where), node);
    }

    [Fact(DisplayName = "ORML-284 AC3 the filter is a non-nullable slot of both nodes, so a node with no filter cannot be written")]
    public void The_filter_cannot_be_forgotten()
    {
        foreach (var (type, name) in new[] { (typeof(UpdateData), "Where"), (typeof(DeleteDataWhere), "Where") })
        {
            var property = type.GetProperty(name)!;
            Assert.Equal(typeof(Node), property.PropertyType);
            var nullability = new System.Reflection.NullabilityInfoContext().Create(property);
            Assert.Equal(System.Reflection.NullabilityState.NotNull, nullability.ReadState);
        }
    }

    [Fact(DisplayName = "ORML-284 AC1 both nodes accept the visitor through the member of their own type")]
    public void Accept_dispatches_by_type()
    {
        var visitor = DispatchProxy.Create<INodeVisitor, Recorder>();
        new UpdateData("t", [Set("a", new IntLit(1))], One).Accept(visitor);
        new DeleteDataWhere("t", One).Accept(visitor);

        Assert.Equal(["UpdateData", "DeleteDataWhere"], ((Recorder)(object)visitor).Seen);
    }

    [Fact(DisplayName = "ORML-284 AC1 an UpdateData is one UPDATE of the quoted table with its assignments in order and its WHERE, the same on both providers")]
    public void UpdateData_text()
    {
        var node = new UpdateData("t", [Set("a", new IntLit(1)), Set("b", new StringLit("it's"))], new Compare(CompareOp.Equal, new ColumnRef("id"), new IntLit(7)));
        const string Expected = "UPDATE \"t\" SET \"a\" = 1, \"b\" = 'it''s' WHERE \"id\" = 7";

        Assert.Equal(Expected, Pg(node));
        Assert.Equal(Expected, Lite(node));
    }

    [Fact(DisplayName = "ORML-284 AC2 a DeleteDataWhere is one DELETE FROM of the quoted table with its WHERE, the same on both providers")]
    public void DeleteDataWhere_text()
    {
        var node = new DeleteDataWhere("t", new Or(new Compare(CompareOp.Equal, A, new IntLit(1)), new IsNull(A)));
        const string Expected = "DELETE FROM \"t\" WHERE (\"a\" = 1 OR \"a\" IS NULL)";

        Assert.Equal(Expected, Pg(node));
        Assert.Equal(Expected, Lite(node));
    }

    [Fact(DisplayName = "ORML-284 AC3 the explicit Always filter is written as WHERE true, for the update and for the delete")]
    public void Always_is_where_true()
    {
        Assert.Equal("UPDATE \"t\" SET \"a\" = NULL WHERE true", Pg(new UpdateData("t", [Set("a", new NullLit())], One)));
        // ORML-353 (D2): SQLite writes the flag of Always as 1.
        var update = new UpdateData("t", [Set("a", new NullLit())], One);
        Assert.Equal("UPDATE \"t\" SET \"a\" = NULL WHERE 1", Lite(update));
        Assert.Equal("DELETE FROM \"t\" WHERE true", Pg(new DeleteDataWhere("t", One)));
        Assert.Equal("DELETE FROM \"t\" WHERE 1", Lite(new DeleteDataWhere("t", One)));
    }

    [Fact(DisplayName = "ORML-284 AC4 a table or column name with a quote or hostile text is one quoted identifier, and hostile text is one quoted literal")]
    public void Hostile_text_is_data()
    {
        var node = new UpdateData(
            "t\"; DROP TABLE t; --",
            [Set("c\"d", new StringLit("'; DROP TABLE t; --")), Set("e\\f", new StringLit("a\\b"))],
            new Compare(CompareOp.Equal, new ColumnRef("w\"x"), new StringLit("it's")));

        Assert.Equal(
            "UPDATE \"t\"\"; DROP TABLE t; --\" SET \"c\"\"d\" = '''; DROP TABLE t; --', \"e\\f\" = 'a\\b' WHERE \"w\"\"x\" = 'it''s'",
            Lite(node));
        Assert.Equal(
            "UPDATE \"t\"\"; DROP TABLE t; --\" SET \"c\"\"d\" = '''; DROP TABLE t; --', \"e\\f\" = E'a\\\\b' WHERE \"w\"\"x\" = 'it''s'",
            Pg(node));
    }

    [Fact(DisplayName = "ORML-284 AC4 a decimal keeps its scale: an unquoted number on PostgreSQL and its exact quoted text on SQLite")]
    public void Decimal_value()
    {
        var node = new UpdateData("t", [Set("price", new DecimalLit(1.50m))], One);

        Assert.Equal("UPDATE \"t\" SET \"price\" = 1.50 WHERE true", Pg(node));
        Assert.Equal("UPDATE \"t\" SET \"price\" = '1.50' WHERE 1", Lite(node));
    }

    [Fact(DisplayName = "ORML-284 AC1 the right-hand side is any value term over the row, in the order the assignments are given")]
    public void Terms_on_the_right()
    {
        var node = new UpdateData("t", [Set("a", new ColumnRef("b")), Set("b", new ColumnRef("a"))], new IsNotNull(A));

        Assert.Equal("UPDATE \"t\" SET \"a\" = \"b\", \"b\" = \"a\" WHERE \"a\" IS NOT NULL", Pg(node));
        Assert.Equal("UPDATE \"t\" SET \"a\" = \"b\", \"b\" = \"a\" WHERE \"a\" IS NOT NULL", Lite(node));
    }

    [Fact(DisplayName = "ORML-284 S1 SQLite plans both nodes as statements, with no rebuild")]
    public void Sqlite_disposition()
    {
        Assert.Equal(Disposition.Statement, SqliteDispositions.Of(new UpdateData("t", [Set("a", new IntLit(1))], One)));
        Assert.Equal(Disposition.Statement, SqliteDispositions.Of(new DeleteDataWhere("t", One)));
        Assert.False(SqliteDispositions.MayRebuild(new UpdateData("t", [Set("a", new IntLit(1))], One)));
        Assert.False(SqliteDispositions.MayRebuild(new DeleteDataWhere("t", One)));
    }

    [Fact(DisplayName = "ORML-284 AC2 the IN-list DeleteData keeps its own node and its text")]
    public void The_in_list_delete_is_unchanged()
    {
        var node = new DeleteData("t", "c", [new IntLit(1), new IntLit(2)]);

        Assert.Equal("DELETE FROM \"t\" WHERE \"c\" IN (1, 2)", Pg(node));
        Assert.Equal("DELETE FROM \"t\" WHERE \"c\" IN (1, 2)", Lite(node));
    }

    public class Recorder : DispatchProxy
    {
        public List<string> Seen { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Seen.Add(args![0]!.GetType().Name);
            return null;
        }
    }
}
