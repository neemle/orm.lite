using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (section 803.8 / 3.3): originating review ORML-282, pass LIGHT, round 0, finding L3 (MAJOR). A type change of a
// column that carries a rule of the table's own must not keep that rule under the new type: SQLite would compare text.
// Fix owed by ORML-394; this test FAILS on head 215d61fd and is NOT held.
public sealed class AlterColumnTypeChangeCheckTests
{
    private sealed record Column(string Name, string Type, bool NotNull = false, int Key = 0);

    private static RoutedCatalog Catalog(string tableSql, Column[] columns)
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = text =>
        {
            if (text.Contains("table_xinfo", StringComparison.Ordinal))
                return Doubles.FakeDatabase.Rows(columns.Select((c, i) => new (string, object?)[]
                {
                    ("cid", (long)i), ("name", c.Name), ("type", c.Type), ("notnull", c.NotNull ? 1L : 0L), ("dflt_value", null),
                    ("pk", (long)c.Key), ("hidden", 0L),
                }).ToArray());
            if (!text.Contains("sqlite_schema", StringComparison.Ordinal)) return null;
            return Doubles.FakeDatabase.Rows(new[] { new (string, object?)[] { ("type", "table"), ("name", "t"), ("tbl_name", "t"), ("sql", tableSql) } });
        };
        return catalog;
    }

    private static readonly Column Id = new("id", "integer", true, 1);

    private static async Task<List<string>> Plan(RoutedCatalog catalog, Node operation)
    {
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner.BeginUnitAsync(connection, [operation], CancellationToken.None);
        var planned = await unit.PlanAsync(operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    [Fact(DisplayName = "L3: a type change refuses a column that carries a rule of the table's own that the new type would read differently")]
    public async Task L3_user_check_survives_type_change()
    {
        var catalog = Catalog("CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer CHECK (\"c\" > 10))", [Id, new("c", "integer")]);
        var change = new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

        await Assert.ThrowsAnyAsync<Exception>(() => Plan(catalog, change));
    }
}
