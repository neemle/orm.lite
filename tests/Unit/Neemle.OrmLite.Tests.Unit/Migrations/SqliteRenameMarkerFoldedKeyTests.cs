// Provenance (ORML-386, FULL, round 1): reviewer-authored, placed unchanged except this line.
using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-386 round 1 (F386-1) at the plan level. The catalogue names the table "Orders" and the marker is keyed
// "column:Orders.deleted_at"; the node states the source as "orders". The planner folds the name for its own trigger
// lookup and for TableOf, so it can resolve the stored spelling from the snapshot it already holds; the re-key must
// use it.
public sealed class SqliteRenameMarkerFoldedKeyTests
{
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

    [Fact(DisplayName = "a rename whose source case differs from the stored table name re-keys the marker the "
        + "catalogue names")]
    public async Task A_folded_source_still_re_keys_its_marker()
    {
        var catalog = Catalog(
            [("table", "Orders", "Orders"), ("table", "orm_object_markers", "orm_object_markers")],
            ("column:Orders.deleted_at", "0100_soft"), ("history:Orders", "1:id:deleted_at::"));

        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner!
            .BeginUnitAsync(connection, [new RenameTable("orders", "purchases")], CancellationToken.None);

        var plan = (await unit.PlanAsync(
            new RenameTable("orders", "purchases"),
            new RoutedCatalog.Transaction(connection), CancellationToken.None)).Select(s => s.Text).ToList();

        Assert.Contains(
            "DELETE FROM \"orm_object_markers\" WHERE lower(\"object_key\") = lower('column:Orders.deleted_at')", plan);
        Assert.Contains(
            "INSERT INTO \"orm_object_markers\" (\"object_key\", \"marker\") "
            + "VALUES ('column:purchases.deleted_at', '0100_soft')", plan);
        Assert.Contains(
            "INSERT INTO \"orm_object_markers\" (\"object_key\", \"marker\") "
            + "VALUES ('history:purchases', '1:id:deleted_at::')", plan);
    }
}
