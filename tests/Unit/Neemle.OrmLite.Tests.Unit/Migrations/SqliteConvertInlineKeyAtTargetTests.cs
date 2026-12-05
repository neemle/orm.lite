using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (803.8): ORML-418, FULL, round 2. A conversion whose delete action is already the target refuses nothing
// and changes nothing (docs/migrations.md, SqliteConvertKeyPlanTests, SqliteForeignKeyConvertRefusalTests). The inline
// refusal must not break that: an inline key at the target needs no rewrite, so it must not be refused.
public sealed class SqliteConvertInlineKeyAtTargetTests
{
    private static RoutedCatalog Catalog(string tableSql)
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = text =>
        {
            if (text.Contains("table_xinfo", StringComparison.Ordinal))
                return FakeDatabase.Rows(new[] { ("id", "integer", 1L), ("p", "integer", 0L) }.Select((c, i) =>
                    new (string, object?)[]
                    {
                        ("cid", (long)i), ("name", c.Item1), ("type", c.Item2), ("notnull", 0L), ("dflt_value", null),
                        ("pk", c.Item3), ("hidden", 0L),
                    }).ToArray());
            if (!text.Contains("sqlite_schema", StringComparison.Ordinal)) return null;
            return FakeDatabase.Rows([new (string, object?)[]
                { ("type", "table"), ("name", "t"), ("tbl_name", "t"), ("sql", tableSql) }]);
        };
        return catalog;
    }

    private static async Task<List<string>> Plan(string tableSql, string target, string referencedColumn = "id")
    {
        Node operation = new ConvertForeignKeyAction(
            "t", "fk", NodeList.Of([new ColumnRef("p")]), target, NodeList.Of([new ColumnRef(referencedColumn)]),
            ReferentialAction.Cascade, ReferentialAction.NoAction, ReferentialAction.NoAction);
        var catalog = Catalog(tableSql);
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner.BeginUnitAsync(
            connection, [operation], CancellationToken.None);
        var planned = await unit.PlanAsync(
            operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    [Fact(DisplayName = "an inline key whose delete action is already the target plans nothing and refuses nothing")]
    public async Task An_inline_key_at_the_target_refuses_nothing()
    {
        var sql = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"p\" integer CONSTRAINT \"fk\" "
            + "REFERENCES \"o\" (\"id\") ON DELETE CASCADE)";

        Assert.Empty(await Plan(sql, "o"));
    }
}
