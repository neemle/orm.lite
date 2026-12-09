using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-386 (ADR a4b0ba86 D-M), the SQLite plan of RenameColumn and RenameTable against a scripted catalogue. The
// property: a marker read is one value-only SELECT that matches the key under lower() and takes the newest row; the
// move statements follow the ALTER; per (old, new) a marker under old moves, a marker under new alone is forgotten
// and neither plans nothing; RenameTable moves the marker of every column the catalogue names.
public sealed class SqliteMarkerMoveHelperTests
{
    private const string Forget = "DELETE FROM \"orm_object_markers\" WHERE lower(\"object_key\") = lower('{0}')";

    private const string Ensure = "CREATE TABLE IF NOT EXISTS \"orm_object_markers\" "
        + "(\"object_key\" text NOT NULL PRIMARY KEY, \"marker\" text NOT NULL)";

    private const string Insert =
        "INSERT INTO \"orm_object_markers\" (\"object_key\", \"marker\") VALUES ('{0}', '{1}')";

    private static DataTable Schema() => FakeDatabase.Rows(
        [
            new (string, object?)[] { ("type", "table"), ("name", "t"), ("tbl_name", "t"), ("sql", "CREATE TABLE t") },
            new (string, object?)[] { ("type", "table"), ("name", "orm_object_markers"),
                ("tbl_name", "orm_object_markers"), ("sql", "CREATE TABLE orm_object_markers") },
        ]);

    private static DataTable Columns(params string[] names) => FakeDatabase.Rows(names.Select((n, i) => new (string, object?)[]
    {
        ("cid", (long)i), ("name", n), ("type", "text"), ("notnull", 0L), ("dflt_value", null), ("pk", 0L), ("hidden", 0L),
    }).ToArray());

    private static RoutedCatalog Catalog(string[] columns, params (string Key, string Value)[] markers) => new(text =>
    {
        if (text.Contains("sqlite_schema", StringComparison.Ordinal)) return Schema();
        if (text.Contains("table_xinfo", StringComparison.Ordinal)) return Columns(columns);
        var row = markers.Where(m => text.Contains("'" + m.Key + "'", StringComparison.Ordinal)).ToArray();
        return row.Length == 0 ? null : FakeDatabase.Rows([("marker", row[0].Value)]);
    });

    private static async Task<List<string>> PlanAsync(RoutedCatalog catalog, Node operation)
    {
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner!
            .BeginUnitAsync(connection, [operation], CancellationToken.None);
        var planned = await unit.PlanAsync(
            operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    private static string[] Move(string oldKey, string newKey, string value) =>
    [
        string.Format(Forget, oldKey), Ensure, string.Format(Forget, newKey), string.Format(Insert, newKey, value),
    ];

    private static int MarkerReads(RoutedCatalog catalog) =>
        catalog.Executed.Count(c => c.Contains("FROM \"orm_object_markers\"", StringComparison.Ordinal));

    private const string Alter = "ALTER TABLE \"t\" RENAME COLUMN \"a\" TO \"b\"";

    [Fact(DisplayName = "a RenameColumn plans the ALTER, then forgets the old key and writes the new one")]
    public async Task A_column_marker_moves_after_the_alter()
    {
        var catalog = Catalog(["a"], ("column:t.a", "0100_soft"));

        var plan = await PlanAsync(catalog, new RenameColumn("t", "a", "b"));

        Assert.Equal([Alter, .. Move("column:t.a", "column:t.b", "0100_soft")], plan);
    }

    [Fact(DisplayName = "a RenameColumn of a column with no marker, and none under the target, plans the ALTER alone "
        + "after exactly one read for each key")]
    public async Task Neither_key_plans_nothing()
    {
        var catalog = Catalog(["a"]);

        var plan = await PlanAsync(catalog, new RenameColumn("t", "a", "b"));

        Assert.Equal([Alter], plan);
        Assert.Equal(2, MarkerReads(catalog));
    }

    [Fact(DisplayName = "a RenameColumn forgets a marker under the target key when the old key has none")]
    public async Task A_stale_target_marker_is_forgotten()
    {
        var catalog = Catalog(["a"], ("column:t.b", "stale"));

        var plan = await PlanAsync(catalog, new RenameColumn("t", "a", "b"));

        Assert.Equal([Alter, string.Format(Forget, "column:t.b")], plan);
    }

    [Fact(DisplayName = "the marker read is one value-only SELECT matching under lower(), newest row first, one row")]
    public async Task The_read_is_one_folded_newest_first_value_select()
    {
        var catalog = Catalog(["a"], ("column:t.a", "v"));

        await PlanAsync(catalog, new RenameColumn("t", "a", "b"));

        Assert.Contains(
            "SELECT \"marker\" FROM \"orm_object_markers\" WHERE lower(\"object_key\") = lower('column:t.a') "
            + "ORDER BY \"rowid\" DESC LIMIT 1",
            catalog.Executed);
    }

    [Fact(DisplayName = "a RenameTable moves the marker of every column the catalogue names, the soft-delete column "
        + "whether or not it is listed, and plans nothing for a column with no marker")]
    public async Task A_table_rename_moves_each_column_marker()
    {
        var catalog = Catalog(["id", "x"], ("column:t.x", "kept"), ("column:t.deleted_at", "0100_soft"));

        var plan = await PlanAsync(catalog, new RenameTable("t", "u"));

        Assert.Equal(
            ["ALTER TABLE \"t\" RENAME TO \"u\"",
                .. Move("column:t.deleted_at", "column:u.deleted_at", "0100_soft"),
                .. Move("column:t.x", "column:u.x", "kept")],
            plan);
    }

    [Fact(DisplayName = "a RenameTable reads sqlite_schema once however many columns the table has")]
    public async Task A_table_rename_reads_the_schema_once()
    {
        var catalog = Catalog(["id", "x", "y"], ("column:t.y", "m"));

        await PlanAsync(catalog, new RenameTable("t", "u"));

        Assert.Equal(1, catalog.Executed.Count(c => c.Contains("sqlite_schema", StringComparison.Ordinal)));
    }

    [Fact(DisplayName = "a column key that another table could own (table a.b beside a table a with a column "
        + "b.deleted_at) is refused by name and plans nothing")]
    public async Task A_key_another_table_could_own_is_refused()
    {
        var schema = FakeDatabase.Rows(
            [
                new (string, object?)[] { ("type", "table"), ("name", "a"), ("tbl_name", "a"), ("sql", "CREATE TABLE a") },
                new (string, object?)[] { ("type", "table"), ("name", "a.b"), ("tbl_name", "a.b"), ("sql", "CREATE TABLE x") },
                new (string, object?)[] { ("type", "table"), ("name", "orm_object_markers"),
                    ("tbl_name", "orm_object_markers"), ("sql", "CREATE TABLE orm_object_markers") },
            ]);
        var catalog = new RoutedCatalog(text =>
        {
            if (text.Contains("sqlite_schema", StringComparison.Ordinal)) return schema;
            if (text.Contains("table_xinfo", StringComparison.Ordinal)) return Columns("id", "b.deleted_at");
            return text.Contains("'column:a.b.deleted_at'", StringComparison.Ordinal)
                ? FakeDatabase.Rows([("marker", "owned by a.b")])
                : null;
        });

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => PlanAsync(catalog, new RenameTable("a", "x")));

        Assert.Contains("column:a.b.deleted_at", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'a.b'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a table named like the target (a rename onto an existing table) does not make the target key "
        + "ambiguous: the engine refuses it, not the marker guard")]
    public async Task The_target_table_name_is_not_an_ambiguity()
    {
        var catalog = Catalog(["id"], ("column:t.deleted_at", "0100_soft"));

        var plan = await PlanAsync(catalog, new RenameTable("t", "orm_object_markers"));

        Assert.Equal("ALTER TABLE \"t\" RENAME TO \"orm_object_markers\"", plan[0]);
    }
}
