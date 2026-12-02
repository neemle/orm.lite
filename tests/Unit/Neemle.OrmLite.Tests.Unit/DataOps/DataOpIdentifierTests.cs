using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-284 U7 on the Unit tier. PostgreSQL cuts a name over 63 bytes without a word, so a long table or column would
// address another one that starts with the same bytes, and these two operations overwrite or delete: the table, every SET
// column and every column the statement reads are held to the limit. SQLite states no limit but reads a and A as one
// column, so an UpdateData that assigns both is refused by name before the unit begins.
public sealed class DataOpIdentifierTests
{
    private static readonly Node Always = new BoolLit(true);

    private static string Long(int bytes) => new('x', bytes);

    private static Assignment Set(string column, Node value) => new(new ColumnRef(column), value);

    public static TheoryData<string, Node, string, string> Over() => new()
    {
        { "the table of an update", new UpdateData(Long(64), [Set("a", new IntLit(1))], Always), "table", Long(64) },
        { "the table of a delete", new DeleteDataWhere(Long(64), Always), "table", Long(64) },
        { "a SET column", new UpdateData("t", [Set("a", new IntLit(1)), Set(Long(64), new IntLit(1))], Always), "column", Long(64) },
        { "a column read in a SET value", new UpdateData("t", [Set("a", new ColumnRef(Long(64)))], Always), "column", Long(64) },
        { "a column read in the filter of an update", new UpdateData("t", [Set("a", new IntLit(1))], new IsNull(new ColumnRef(Long(64)))), "column", Long(64) },
        { "a column read in the filter of a delete", new DeleteDataWhere("t", new IsNull(new ColumnRef(Long(64)))), "column", Long(64) },
        { "a column read deep in the filter", new DeleteDataWhere("t", new Not(new Or(new IsNull(new ColumnRef("a")), new IsNull(new ColumnRef(Long(64)))))), "column", Long(64) },
        { "a multi-byte name counted in bytes", new DeleteDataWhere("t", new IsNull(new ColumnRef(new string('é', 32)))), "column", new string('é', 32) },
    };

    [Theory(DisplayName = "ORML-284 U7 a table, a SET column or a column the statement reads over the PostgreSQL limit is refused by kind and name")]
    [MemberData(nameof(Over))]
    public void Postgres_refuses_a_name_over_the_limit(string what, Node node, string kind, string name)
    {
        var refusal = Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(node, PostgresProvider.Instance));

        Assert.Equal((kind, name, "postgres", 63), (refusal.Kind, refusal.Name, refusal.Provider, refusal.Limit));
        Assert.True(what.Length > 0);
    }

    [Fact(DisplayName = "ORML-284 U7 a name of exactly 63 bytes passes on PostgreSQL")]
    public void The_limit_itself_passes()
    {
        DdlCompiler.Validate(new UpdateData(Long(63), [Set(Long(63), new ColumnRef(Long(63)))], new IsNull(new ColumnRef(Long(63)))), PostgresProvider.Instance);
        DdlCompiler.Validate(new DeleteDataWhere(Long(63), new IsNull(new ColumnRef(Long(63)))), PostgresProvider.Instance);
    }

    [Theory(DisplayName = "ORML-284 U7 SQLite states no limit, so the long names of the same statements pass")]
    [MemberData(nameof(Over))]
    public void Sqlite_has_no_limit(string what, Node node, string kind, string name)
    {
        DdlCompiler.Validate(node, SqliteProvider.Instance);
        Assert.True(what.Length > 0 && kind.Length > 0 && name.Length > 0);
    }

    [Fact(DisplayName = "ORML-284 U7 SQLite refuses an UpdateData that assigns a and A, by both names and the table, before the unit")]
    public void Sqlite_refuses_case_folded_duplicates()
    {
        var node = new UpdateData("Orders", [Set("Total", new IntLit(1)), Set("a", new IntLit(2)), Set("TOTAL", new IntLit(3))], Always);

        var refusal = Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate([node]));

        Assert.Contains("'Total'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'TOTAL'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'Orders'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("UpdateData", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-284 U7 SQLite folds ASCII letters only: a differently cased non-ASCII name is another column, and PostgreSQL reads a and A as two columns")]
    public void The_fold_is_the_ascii_fold()
    {
        var other = new UpdateData("t", [Set("é", new IntLit(1)), Set("É", new IntLit(2))], Always);
        var pair = new UpdateData("t", [Set("a", new IntLit(1)), Set("A", new IntLit(2))], Always);

        SqliteProvider.Instance.Planner!.Validate([other]);
        PostgresProvider.Instance.Planner?.Validate([pair]);
        DdlCompiler.Validate(pair, PostgresProvider.Instance);
    }

    [Fact(DisplayName = "ORML-284 U7 the fold also holds inside a script of the SQLite planner, and distinct columns pass")]
    public void The_fold_holds_inside_a_script()
    {
        var pair = new UpdateData("t", [Set("a", new IntLit(1)), Set("A", new IntLit(2))], Always);

        Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate([new Script([pair])]));
        SqliteProvider.Instance.Planner!.Validate([new UpdateData("t", [Set("a", new IntLit(1)), Set("b", new IntLit(2))], Always)]);
    }
}
