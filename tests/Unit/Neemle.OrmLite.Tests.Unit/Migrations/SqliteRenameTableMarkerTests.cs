using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-386 (ADR D-L2, D-Speed, D-Text), the SQLite plan of RenameTable against a scripted catalogue. The property:
// a marker the library keeps under the name of a table (the soft-delete one, column:<table>.deleted_at) belongs to
// the table, so the rename plans, in the same unit and after the ALTER, one re-key per marker that exists, built with
// the new name as the node states it, and nothing for a marker that does not exist; the schema is read once.
public sealed class SqliteRenameTableMarkerTests
{
    private const string MarkerTable = "orm_object_markers";

    private const string Alter = "ALTER TABLE \"t\" RENAME TO \"u\"";

    private const string Forget = "DELETE FROM \"orm_object_markers\" WHERE lower(\"object_key\") = lower('{0}')";

    private const string Ensure = "CREATE TABLE IF NOT EXISTS \"orm_object_markers\" "
        + "(\"object_key\" text NOT NULL PRIMARY KEY, \"marker\" text NOT NULL)";

    private const string Insert =
        "INSERT INTO \"orm_object_markers\" (\"object_key\", \"marker\") VALUES ('{0}', '{1}')";

    private static readonly (string Type, string Name, string Table) Table = ("table", "t", "t");

    private static readonly (string Type, string Name, string Table) Markers = ("table", MarkerTable, MarkerTable);

    private static DataTable Schema(params (string Type, string Name, string Table)[] objects) =>
        FakeDatabase.Rows(objects.Select(o => new (string, object?)[]
        {
            ("type", o.Type), ("name", o.Name), ("tbl_name", o.Table), ("sql", "CREATE " + o.Type + " " + o.Name),
        }).ToArray());

    private static RoutedCatalog Catalog(
        (string Type, string Name, string Table)[] objects, params (string Key, string Value)[] markers) =>
        new(text =>
        {
            if (text.Contains("sqlite_schema", StringComparison.Ordinal)) return Schema(objects);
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

    private static int SchemaReads(RoutedCatalog catalog) =>
        catalog.Executed.Count(c => c.Contains("sqlite_schema", StringComparison.Ordinal));

    [Fact(DisplayName = "a rename of a table with only the soft-delete marker re-keys that one")]
    public async Task Only_the_soft_delete_marker_moves()
    {
        var catalog = Catalog([Table, Markers], ("column:t.deleted_at", "0100_soft"));

        var plan = await PlanAsync(catalog, new RenameTable("t", "u"));

        Assert.Equal([Alter, .. Move("column:t.deleted_at", "column:u.deleted_at", "0100_soft")], plan);
    }

    [Fact(DisplayName = "a rename of a table with no marker table, or no marker of its own, plans the ALTER alone "
        + "and reads no marker it cannot hold")]
    public async Task No_marker_plans_the_alter_alone()
    {
        var without = Catalog([Table]);
        var other = Catalog([Table, Markers], ("column:other.deleted_at", "0100_soft"));

        Assert.Equal([Alter], await PlanAsync(without, new RenameTable("t", "u")));
        Assert.Equal([Alter], await PlanAsync(other, new RenameTable("t", "u")));

        Assert.DoesNotContain(without.Executed, c => c.Contains(MarkerTable, StringComparison.Ordinal));
        Assert.Equal(2, other.Executed.Count(c => c.Contains("FROM \"orm_object_markers\"", StringComparison.Ordinal)));
    }

    [Fact(DisplayName = "a marker value moves as it is, one with a quote included, and the new key keeps the "
        + "spelling of the node")]
    public async Task The_value_moves_unchanged_under_the_spelling_of_the_node()
    {
        var catalog = Catalog([Table, Markers], ("column:t.deleted_at", "x'y"));

        var plan = await PlanAsync(catalog, new RenameTable("t", "U"));

        Assert.Equal(
            [Alter.Replace("\"u\"", "\"U\"", StringComparison.Ordinal),
                .. Move("column:t.deleted_at", "column:U.deleted_at", "x''y")],
            plan);
    }

    [Fact(DisplayName = "a successful rename reads sqlite_schema once, with markers and without")]
    public async Task A_successful_plan_reads_the_schema_once()
    {
        var marked = Catalog([Table, Markers], ("column:t.deleted_at", "0100_soft"));
        var bare = Catalog([Table]);
        var empty = Catalog([Table, Markers]);

        await PlanAsync(marked, new RenameTable("t", "u"));
        await PlanAsync(bare, new RenameTable("t", "u"));
        await PlanAsync(empty, new RenameTable("t", "u"));

        Assert.Equal([1, 1, 1], [SchemaReads(marked), SchemaReads(bare), SchemaReads(empty)]);
    }


}
