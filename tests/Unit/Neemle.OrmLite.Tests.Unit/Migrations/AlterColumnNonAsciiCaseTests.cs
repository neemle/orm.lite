using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-437 (section 802 finding on ORML-282): SQLite folds the case of ASCII letters in a name and of nothing else, so a table
// may hold the columns "é" and "É". The column a call names is the column edited, and the reader scan tells the two apart
// as the engine does.
public sealed class AlterColumnNonAsciiCaseTests
{
    private const string Both = "CREATE TABLE \"s\" (\"id\" integer NOT NULL PRIMARY KEY, \"é\" integer, \"É\" integer)";

    private static RoutedCatalog Catalog(string tableSql, (string Name, string Type, int Key)[] columns, params (string Type, string Name, string Table, string Sql)[] more)
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = text =>
        {
            if (text.Contains("table_xinfo", StringComparison.Ordinal))
                return FakeDatabase.Rows(columns.Select((c, i) => new (string, object?)[]
                {
                    ("cid", (long)i), ("name", c.Name), ("type", c.Type), ("notnull", 0L), ("dflt_value", null), ("pk", (long)c.Key), ("hidden", 0L),
                }).ToArray());
            if (!text.Contains("sqlite_schema", StringComparison.Ordinal)) return null;
            var rows = new List<(string Type, string Name, string Table, string Sql)> { ("table", "s", "s", tableSql) };
            rows.AddRange(more);
            return FakeDatabase.Rows(rows.Select(r => new (string, object?)[]
                { ("type", r.Type), ("name", r.Name), ("tbl_name", r.Table), ("sql", r.Sql) }).ToArray());
        };
        return catalog;
    }

    private static readonly (string Name, string Type, int Key)[] Pair = [("id", "integer", 1), ("é", "integer", 0), ("É", "integer", 0)];

    private static async Task<List<string>> Plan(RoutedCatalog catalog, Node operation)
    {
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner.BeginUnitAsync(connection, [operation], CancellationToken.None);
        var planned = await unit.PlanAsync(operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    private static string Created(IEnumerable<string> statements) => statements.Single(s => s.StartsWith("CREATE TABLE", StringComparison.Ordinal));

    [Theory(DisplayName = "a facet change of the column that is named edits that column and leaves its twin of another non-ASCII case as stored")]
    [InlineData("É", "\"é\" integer,", "\"É\" integer NOT NULL DEFAULT 7")]
    [InlineData("é", "\"é\" integer NOT NULL DEFAULT 7", "\"É\" integer")]
    public async Task Facets_edit_the_named_column(string named, string kept, string edited)
    {
        var plan = await Plan(Catalog(Both, Pair), new AlterColumn("s", named, Default: new IntLit(7), Nullable: false));

        var created = Created(plan);
        Assert.Contains(kept, created, StringComparison.Ordinal);
        Assert.Contains(edited, created, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a type change names the column it changes, whichever of the two is declared first")]
    public async Task Type_change_edits_the_named_column()
    {
        var change = new AlterColumn("s", "É", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

        var created = Created(await Plan(Catalog(Both, Pair), change));
        var reversed = Created(await Plan(
            Catalog("CREATE TABLE \"s\" (\"id\" integer NOT NULL PRIMARY KEY, \"É\" integer, \"é\" integer)", [("id", "integer", 1), ("É", "integer", 0), ("é", "integer", 0)]), change));

        Assert.Contains("\"é\" integer", created, StringComparison.Ordinal);
        Assert.Contains("\"É\" text", created, StringComparison.Ordinal);
        Assert.Contains("\"É\" text", reversed, StringComparison.Ordinal);
        Assert.Contains("\"é\" integer", reversed, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the stale-type guard reads the stored type of the column that is named, not of its twin")]
    public async Task Guard_reads_the_named_column()
    {
        var table = "CREATE TABLE \"s\" (\"id\" integer NOT NULL PRIMARY KEY, \"é\" integer, \"É\" text)";
        var columns = new[] { ("id", "integer", 1), ("é", "integer", 0), ("É", "text", 0) };

        var refusal = await Assert.ThrowsAnyAsync<Exception>(() =>
            Plan(Catalog(table, columns), new AlterColumn("s", "É", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text))));
        Assert.Contains("É", refusal.Message, StringComparison.Ordinal);
        Assert.NotEmpty(await Plan(Catalog(table, columns), new AlterColumn("s", "é", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text))));
    }

    [Fact(DisplayName = "a key flag of the twin does not stop the change of the named column")]
    public async Task Key_flag_is_the_named_columns()
    {
        var table = "CREATE TABLE \"s\" (\"é\" integer NOT NULL PRIMARY KEY, \"É\" integer)";
        var columns = new[] { ("é", "integer", 1), ("É", "integer", 0) };

        Assert.NotEmpty(await Plan(Catalog(table, columns), new AlterColumn("s", "É", Nullable: false)));
        await Assert.ThrowsAsync<NotSupportedException>(() => Plan(Catalog(table, columns), new AlterColumn("s", "é", Nullable: false)));
    }

    [Fact(DisplayName = "a column that exists only in the other non-ASCII case is not found")]
    public async Task Other_case_is_another_name()
    {
        var table = "CREATE TABLE \"s\" (\"id\" integer NOT NULL PRIMARY KEY, \"é\" integer)";

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Plan(Catalog(table, [("id", "integer", 1), ("é", "integer", 0)]), new AlterColumn("s", "É", Nullable: false)));

        Assert.Contains("'É'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an ASCII case difference is still the same column, as SQLite reads it")]
    public async Task Ascii_case_is_the_same_name()
    {
        var table = "CREATE TABLE \"s\" (\"id\" integer NOT NULL PRIMARY KEY, \"Ab\" integer)";

        var created = Created(await Plan(Catalog(table, [("id", "integer", 1), ("Ab", "integer", 0)]), new AlterColumn("s", "aB", Nullable: false)));

        Assert.Contains("\"Ab\" integer NOT NULL", created, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a reader of one non-ASCII case does not block the change of the other, and still blocks the change of its own column")]
    [InlineData("CREATE VIEW v AS SELECT \"É\" FROM s", "é", "É")]
    [InlineData("CREATE VIEW v AS SELECT \"é\" FROM s", "É", "é")]
    public async Task Readers_tell_the_twins_apart(string view, string free, string read)
    {
        var catalog = Catalog(Both, Pair, ("view", "v", "s", view));

        Assert.NotEmpty(await Plan(catalog, new AlterColumn("s", free, new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text))));
        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() =>
            Plan(catalog, new AlterColumn("s", read, new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text))));
        Assert.Contains("the view 'v'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a rule written in the column of the twin that reads the named column is a reader of it, and is not skipped as its own definition")]
    public void Twin_rule_is_scanned()
    {
        var parsed = SqliteSqlText.ParseTable("CREATE TABLE \"s\" (\"é\" integer CHECK (\"É\" > 1), \"É\" integer)");
        var where = "column 'É' of table 's'";

        Assert.Throws<NotSupportedException>(() => SqliteColumnReaders.RefuseInDefinitions(parsed.Definitions, "É", where));
        SqliteColumnReaders.RefuseInDefinitions(parsed.Definitions, "é", where);
    }

    [Fact(DisplayName = "a token names a column as SQLite compares names: ASCII letters folded, no other letter")]
    public void Tokens_compare_as_sqlite_does()
    {
        var tokens = SqliteSqlText.Tokenize("É \"É\" 'É' sELect");

        Assert.Equal([true, true], tokens.Take(2).Select(t => t.Names("É")));
        Assert.Equal([false, false, false], tokens.Take(3).Select(t => t.Names("é")));
        Assert.True(tokens[2].MayName("É"));
        Assert.False(tokens[2].MayName("é"));
        Assert.True(tokens[3].IsWord("SELECT"));
    }
}
