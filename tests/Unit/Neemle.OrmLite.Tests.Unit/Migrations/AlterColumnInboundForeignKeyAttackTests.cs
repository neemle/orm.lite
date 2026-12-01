using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// HELD (section 803.8): routed to ORML-417; remove the Skip with its tests/unit-allowlist.txt line when it lands, and the test must then pass.
// Provenance (section 803.8 / 3.3): originating review ORML-282, pass FULL, round 1, block F3.
// Attack F3: a type change of a parent key that another table's foreign key names (PostgreSQL refuses it).
public sealed class AlterColumnInboundForeignKeyAttackTests
{
    private const string Held = "HELD (§803.8): ORML-417 owes the refusal (or the documented gap) of a SQLite type change under a foreign key or a view.";

    private sealed record Column(string Name, string Type, bool NotNull = false, int Key = 0);

    private static readonly Column Id = new("id", "integer", true, 1);

    private static readonly Column Other = new("z", "text");

    private static RoutedCatalog Catalog(string tableSql, Column[] columns, params (string Type, string Name, string Table, string Sql)[] more)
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
            var rows = new List<(string Type, string Name, string Table, string Sql)> { ("table", "t", "t", tableSql) };
            rows.AddRange(more);
            return Doubles.FakeDatabase.Rows(rows.Select(r => new (string, object?)[]
                { ("type", r.Type), ("name", r.Name), ("tbl_name", r.Table), ("sql", r.Sql) }).ToArray());
        };
        return catalog;
    }

    private static async Task<List<string>> Plan(RoutedCatalog catalog, Node operation)
    {
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner.BeginUnitAsync(connection, [operation], CancellationToken.None);
        var planned = await unit.PlanAsync(operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    [Fact(Skip = Held, DisplayName = "F3: a type change of a column that another table's foreign key references is refused by name before any statement")]
    public async Task Inbound_reference_refuses_the_parent_type_change()
    {
        var catalog = Catalog(
            "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer UNIQUE, \"z\" text)",
            [Id, new("c", "integer"), Other],
            ("table", "child", "child", "CREATE TABLE \"child\" (\"id\" integer NOT NULL PRIMARY KEY, \"p\" integer REFERENCES \"t\" (\"c\"))"));
        var change = new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => Plan(catalog, change));

        Assert.Contains("column 'c' of table 't'", refusal.Message, StringComparison.Ordinal);
    }
}
