using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-278 on the Unit tier: the text of a foreign key with every referential action, in each position, with one and
// with two columns. PostgreSQL renders the builder's own operation; SQLite has no text for an AddForeignKey (it rebuilds
// the table from its catalog, which the Integration tier reads back), so what is rendered here is the clause a rebuilt
// CREATE TABLE writes for the constraint, from the same ForeignKeyDef.
public sealed class ForeignKeyRenderingTests
{
    private static readonly (ReferentialAction Action, string Text)[] Spellings =
    [
        (ReferentialAction.NoAction, "NO ACTION"),
        (ReferentialAction.Restrict, "RESTRICT"),
        (ReferentialAction.Cascade, "CASCADE"),
        (ReferentialAction.SetNull, "SET NULL"),
    ];

    public static TheoryData<ReferentialAction, string> Actions()
    {
        var data = new TheoryData<ReferentialAction, string>();
        foreach (var (action, text) in Spellings) data.Add(action, text);
        return data;
    }

    private const string Alter = "ALTER TABLE \"child\" ADD CONSTRAINT \"fk\" FOREIGN KEY ";

    private static string Postgres(Action<MigrationBuilder> build) =>
        Assert.Single(Rendered(build));

    private static IReadOnlyList<string> Rendered(Action<MigrationBuilder> build)
    {
        var builder = ForeignKeyNodes.Builder();
        build(builder);
        return builder.Render(PostgresProvider.Instance);
    }

    private static string SqliteTable(ReferentialAction? onDelete, ReferentialAction? onUpdate, params string[] columns)
    {
        var key = new ForeignKeyDef(
            "fk", ForeignKeyNodes.Columns(columns), "parent", ForeignKeyNodes.Columns(columns.Select(c => "p_" + c).ToArray()),
            onDelete, onUpdate);
        var table = new CreateTable(
            "child", [new ColumnDef("a", new TypeRef(ColumnType.Int32)), new ColumnDef("b", new TypeRef(ColumnType.Int32))], [key]);
        return Assert.Single(DdlCompiler.Compile(table, SqliteProvider.Instance)).Text;
    }

    [Fact(DisplayName = "PostgreSQL writes no action clause when none is given")]
    public void No_action_no_clause() =>
        Assert.Equal(
            Alter + "(\"a\") REFERENCES \"parent\" (\"id\")",
            Postgres(b => b.AddForeignKey("fk", "child", "a", "parent", "id")));

    [Theory(DisplayName = "PostgreSQL writes each action as ON DELETE, and as ON UPDATE, for one column")]
    [MemberData(nameof(Actions))]
    public void Postgres_one_column(ReferentialAction action, string text)
    {
        Assert.Equal(
            Alter + "(\"a\") REFERENCES \"parent\" (\"id\") ON DELETE " + text,
            Postgres(b => b.AddForeignKeyWithActions("fk", "child", "a", "parent", "id", action)));
        Assert.Equal(
            Alter + "(\"a\") REFERENCES \"parent\" (\"id\") ON UPDATE " + text,
            Postgres(b => b.AddForeignKeyWithActions("fk", "child", "a", "parent", "id", null, action)));
    }

    [Theory(DisplayName = "PostgreSQL writes each action as ON DELETE, and as ON UPDATE, for two columns, in the order given")]
    [MemberData(nameof(Actions))]
    public void Postgres_two_columns(ReferentialAction action, string text)
    {
        Assert.Equal(
            Alter + "(\"b\", \"a\") REFERENCES \"parent\" (\"y\", \"x\") ON DELETE " + text,
            Postgres(b => b.AddCompositeForeignKey("fk", "child", ["b", "a"], "parent", ["y", "x"], action)));
        Assert.Equal(
            Alter + "(\"b\", \"a\") REFERENCES \"parent\" (\"y\", \"x\") ON UPDATE " + text,
            Postgres(b => b.AddCompositeForeignKey("fk", "child", ["b", "a"], "parent", ["y", "x"], null, action)));
    }

    [Fact(DisplayName = "PostgreSQL writes ON UPDATE before ON DELETE when both are given, whichever pair")]
    public void Postgres_both_positions()
    {
        foreach (var (onDelete, delete) in Spellings)
            foreach (var (onUpdate, update) in Spellings)
                Assert.Equal(
                    Alter + "(\"a\", \"b\") REFERENCES \"parent\" (\"x\", \"y\") ON UPDATE " + update + " ON DELETE " + delete,
                    Postgres(b => b.AddCompositeForeignKey("fk", "child", ["a", "b"], "parent", ["x", "y"], onDelete, onUpdate)));
    }

    [Theory(DisplayName = "the SQLite clause of a rebuilt table writes each action as ON DELETE and as ON UPDATE, for one column and for two")]
    [MemberData(nameof(Actions))]
    public void Sqlite_clause(ReferentialAction action, string text)
    {
        Assert.Contains("FOREIGN KEY (\"a\") REFERENCES \"parent\" (\"p_a\") ON DELETE " + text + ")", SqliteTable(action, null, "a"), StringComparison.Ordinal);
        Assert.Contains("FOREIGN KEY (\"a\") REFERENCES \"parent\" (\"p_a\") ON UPDATE " + text + ")", SqliteTable(null, action, "a"), StringComparison.Ordinal);
        Assert.Contains("FOREIGN KEY (\"a\", \"b\") REFERENCES \"parent\" (\"p_a\", \"p_b\") ON DELETE " + text + ")", SqliteTable(action, null, "a", "b"), StringComparison.Ordinal);
        Assert.Contains("FOREIGN KEY (\"a\", \"b\") REFERENCES \"parent\" (\"p_a\", \"p_b\") ON UPDATE " + text + ")", SqliteTable(null, action, "a", "b"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the SQLite clause writes ON UPDATE before ON DELETE when both are given, and neither when none is")]
    public void Sqlite_both_and_none()
    {
        Assert.Contains(
            "(\"p_a\", \"p_b\") ON UPDATE CASCADE ON DELETE SET NULL)",
            SqliteTable(ReferentialAction.SetNull, ReferentialAction.Cascade, "a", "b"), StringComparison.Ordinal);
        Assert.EndsWith("(\"p_a\"))", SqliteTable(null, null, "a"), StringComparison.Ordinal);
    }
}
