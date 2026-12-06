using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-353 (D2): SQLite reads the bare words true and false as a column of that name when the table has one, so the
// SQLite serializer writes a flag as 1 or 0 in every expression and keeps the words only inside a column DEFAULT,
// which cannot see columns and whose text the schema and orphan readers expect. PostgreSQL writes the words
// everywhere, as it did.
public sealed class SqliteFlagLiteralTests
{
    private static string Text(ISqlProvider provider, Node node) => provider.CreateSerializer().Serialize(node).Text;

    private static Node Table(Node? @default, CheckDef? check = null) => new CreateTable("t", NodeList.Of(
    [
        new ColumnDef("id", new TypeRef(ColumnType.Int64), false, true),
        new ColumnDef("active", new TypeRef(ColumnType.Bool), false, false, @default) { Check = check },
    ]));

    private static Select Query(Node where) =>
        new(NodeList.Of([new ColumnRef("id")]), new TableRef("t"), new Where(NodeList.Of([where])));

    private static Node Index(ISqlProvider provider, bool flag) => Assert.Single(new MigrationBuilder(provider)
        .CreateUniqueIndex("uq", "t", new[] { "email" }, IndexCondition.Of("active", IndexFilterOp.Equal, flag)).Nodes);

    [Theory(DisplayName = "an index filter on a flag is 1 or 0 on SQLite and true or false on PostgreSQL")]
    [InlineData(true, "1", "true")]
    [InlineData(false, "0", "false")]
    public void An_index_filter_writes_a_number_on_sqlite(bool flag, string sqlite, string postgres)
    {
        var lite = SqliteProvider.Instance;
        Assert.EndsWith("WHERE \"active\" = " + sqlite, Text(lite, Index(lite, flag)));
        Assert.EndsWith(
            "WHERE \"active\" = " + postgres, Text(PostgresProvider.Instance, Index(PostgresProvider.Instance, flag)));
    }

    [Fact(DisplayName = "a flag in a WHERE, in a comparison and as a bare predicate is 1 or 0 on SQLite")]
    public void A_where_writes_a_number_on_sqlite()
    {
        var compared = Text(
            SqliteProvider.Instance, Query(new Compare(CompareOp.Equal, new ColumnRef("active"), new BoolLit(true))));
        var bare = Text(SqliteProvider.Instance, Query(new BoolLit(false)));

        Assert.EndsWith("WHERE \"active\" = 1", compared);
        Assert.EndsWith("WHERE 0", bare);
    }

    [Fact(DisplayName = "a flag in a CHECK and in a projection is 1 or 0 on SQLite")]
    public void A_check_and_a_projection_write_a_number_on_sqlite()
    {
        var check = new CheckDef("ck", new Compare(CompareOp.NotEqual, new ColumnRef("active"), new BoolLit(false)));
        var table = Text(SqliteProvider.Instance, Table(null, check));
        var projection = Text(SqliteProvider.Instance, new Select(NodeList.Of([new BoolLit(true)]), new TableRef("t")));

        Assert.Contains("CHECK (\"active\" <> 0)", table);
        Assert.Equal("SELECT 1 FROM \"t\"", projection);
    }

    [Theory(DisplayName = "a column DEFAULT keeps the words true and false on SQLite, where it cannot see a column")]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    public void A_default_keeps_the_words_on_sqlite(bool flag, string spelled)
    {
        var text = Text(SqliteProvider.Instance, Table(new BoolLit(flag)));

        Assert.Contains("\"active\" ", text);
        Assert.Contains(" NOT NULL DEFAULT " + spelled + ")", text);
    }

    [Fact(DisplayName = "the clause after a DEFAULT is a number again: the words are kept for the default only")]
    public void The_default_context_ends_with_the_default()
    {
        var check = new CheckDef("ck", new Compare(CompareOp.Equal, new ColumnRef("active"), new BoolLit(true)));
        var text = Text(SqliteProvider.Instance, Table(new BoolLit(false), check));

        Assert.Contains("DEFAULT false", text);
        Assert.Contains("CHECK (\"active\" = 1)", text);
        Assert.DoesNotContain("true", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an added column keeps the word in its DEFAULT")]
    public void An_added_column_keeps_the_words_in_its_default()
    {
        var column = new ColumnDef("flag", new TypeRef(ColumnType.Bool), false, false, new BoolLit(true));

        Assert.EndsWith("DEFAULT true", Text(SqliteProvider.Instance, new AddColumn("t", column, false)));
    }

    [Fact(DisplayName = "PostgreSQL still writes true and false in every context")]
    public void Postgres_writes_the_words()
    {
        var provider = PostgresProvider.Instance;
        var compared = new Compare(CompareOp.Equal, new ColumnRef("active"), new BoolLit(false));

        Assert.Contains("DEFAULT true", Text(provider, Table(new BoolLit(true))));
        Assert.EndsWith("WHERE \"active\" = false", Text(provider, Query(compared)));
        Assert.EndsWith("WHERE true", Text(provider, Query(new BoolLit(true))));
    }
}
