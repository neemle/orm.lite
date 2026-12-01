using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (section 803.8 / 3.3): originating review ORML-282, pass FULL, round 1, block F1.
// Attack F1: a table-level CHECK that reads the altered column survives a SQLite type change (PostgreSQL refuses it).
public sealed class AlterColumnTableCheckAttackTests
{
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

    [Fact(DisplayName = "F1: a type change of a column that a table-level CHECK reads is refused by name before any statement")]
    public async Task Table_level_check_refuses_the_type_change()
    {
        var catalog = Catalog(
            "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer, \"z\" text, CHECK (\"c\" > 10))",
            [Id, new("c", "integer"), Other]);
        var change = new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => Plan(catalog, change));

        Assert.Contains("column 'c' of table 't'", refusal.Message, StringComparison.Ordinal);
    }
}
