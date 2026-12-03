using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.InsertFromSelect;

// ORML-285 U6 on the Unit tier. PostgreSQL cuts a name over 63 bytes without a word, so a long target, source table, alias or
// column would address another object that starts with the same bytes: every name the node writes is held to the limit before
// any statement. SQLite states no limit but reads a and A as one column, so a target list or conflict key naming both is
// refused by name before the unit begins.
public sealed class InsertSelectIdentifierTests
{
    private static string Long(int bytes) => new('x', bytes);

    private static Select Source(Node term, string table = "src", string alias = "s", Node? where = null, Node? join = null) =>
        new([term], new TableRef(table, alias), where is null ? null : new Where([where]), Joins: join is null ? null : [join]);

    private static Node Insert(Select source, string table = "t", string column = "a", string? key = null) =>
        new InsertSelect(table, [new ColumnRef(column)], source, key is null ? null : new Conflict([new ColumnRef(key)]));

    public static TheoryData<string, Node, string, string> Over() => new()
    {
        { "the target table", Insert(Source(new IntLit(1)), table: Long(64)), "table", Long(64) },
        { "a target column", Insert(Source(new IntLit(1)), column: Long(64)), "column", Long(64) },
        { "the source table", Insert(Source(new IntLit(1), table: Long(64))), "table", Long(64) },
        { "the alias of the source", Insert(Source(new IntLit(1), alias: Long(64))), "alias", Long(64) },
        { "a column read in the projection", Insert(Source(new ColumnRef(Long(64), new AliasRef("s")))), "column", Long(64) },
        { "the alias a column is qualified by", Insert(Source(new ColumnRef("a", new AliasRef(Long(64))))), "alias", Long(64) },
        { "a column read in the filter", Insert(Source(new IntLit(1), where: new IsNull(new ColumnRef(Long(64))))), "column", Long(64) },
        { "a joined table", Insert(Source(new IntLit(1), join: new InnerJoin(new TableRef(Long(64), "o"), new BoolLit(true)))), "table", Long(64) },
        { "the alias of a joined table", Insert(Source(new IntLit(1), join: new LeftJoin(new TableRef("o", Long(64)), new BoolLit(true)))), "alias", Long(64) },
        { "a column of a join condition", Insert(Source(new IntLit(1), join: new LeftJoin(new TableRef("o", "o"), new IsNull(new ColumnRef(Long(64)))))), "column", Long(64) },
        { "a conflict key column", Insert(Source(new IntLit(1)), key: Long(64)), "column", Long(64) },
        { "a multi-byte name counted in bytes", Insert(Source(new IntLit(1)), column: new string('é', 32)), "column", new string('é', 32) },
    };

    [Theory(DisplayName = "ORML-285 U6 a table, column or alias the node writes, over the PostgreSQL limit, is refused by kind and name")]
    [MemberData(nameof(Over))]
    public void Postgres_refuses_a_name_over_the_limit(string what, Node node, string kind, string name)
    {
        var refusal = Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(node, PostgresProvider.Instance));

        Assert.Equal((kind, name, "postgres", 63), (refusal.Kind, refusal.Name, refusal.Provider, refusal.Limit));
        Assert.True(what.Length > 0);
    }

    [Fact(DisplayName = "ORML-285 U6 names of exactly 63 bytes pass on PostgreSQL, in every place")]
    public void The_limit_itself_passes()
    {
        var source = Source(
            new ColumnRef(Long(63), new AliasRef(Long(63))), Long(63), Long(63),
            new IsNull(new ColumnRef(Long(63))),
            new InnerJoin(new TableRef(Long(63), Long(62)), new IsNull(new ColumnRef(Long(63)))));

        DdlCompiler.Validate(Insert(source, Long(63), Long(63), Long(63)), PostgresProvider.Instance);
    }

    [Theory(DisplayName = "ORML-285 U6 SQLite states no limit, so the long names of the same statements pass")]
    [MemberData(nameof(Over))]
    public void Sqlite_has_no_limit(string what, Node node, string kind, string name)
    {
        DdlCompiler.Validate(node, SqliteProvider.Instance);
        Assert.True(what.Length > 0 && kind.Length > 0 && name.Length > 0);
    }

    private static Node Two(string first, string second, string? key1 = null, string? key2 = null) =>
        new InsertSelect(
            "Orders", [new ColumnRef(first), new ColumnRef(second)],
            new Select([new IntLit(1), new IntLit(2)], new TableRef("src", "s")),
            key1 is null ? null : new Conflict([new ColumnRef(key1), new ColumnRef(key2!)]));

    [Fact(DisplayName = "ORML-285 U6 SQLite refuses a target list that names a and A, by both names, the table and the node, before the unit")]
    public void Sqlite_refuses_case_folded_targets()
    {
        var refusal = Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate([Two("Total", "TOTAL")]));

        Assert.Contains("'Total'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'TOTAL'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'Orders'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("InsertSelect", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("inserts into the columns", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-285 U6 SQLite refuses a conflict key that names a and A, and says it is the key")]
    public void Sqlite_refuses_case_folded_keys()
    {
        var refusal = Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate([Two("a", "b", "k", "K")]));

        Assert.Contains("'k'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'K'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("conflict key", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-285 U6 SQLite folds ASCII letters only, PostgreSQL reads a and A as two columns, distinct columns pass, and the fold holds inside a script")]
    public void The_fold_is_the_ascii_fold()
    {
        SqliteProvider.Instance.Planner!.Validate([Two("é", "É")]);
        SqliteProvider.Instance.Planner!.Validate([Two("a", "b", "k", "l")]);
        DdlCompiler.Validate(Two("a", "A", "k", "K"), PostgresProvider.Instance);
        Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate([new Script([Two("a", "A")])]));
    }
}
