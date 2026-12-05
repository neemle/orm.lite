using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (803.8): ORML-418, FULL, round 2. The conversion finds the stored key by name, and SQLite compares
// identifiers under the ASCII fold only: a key stored as FK is the key a conversion naming fk converts, table-level
// and inline alike. An ordinal comparison hides the key and the conversion reports itself applied over nothing.
public sealed class SqliteConvertKeyNameFoldTests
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

    [Fact(DisplayName = "a table-level key stored under another ASCII case is the key the conversion converts")]
    public async Task A_table_level_key_folds_its_name()
    {
        var sql = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"p\" integer, CONSTRAINT \"FK\" "
            + "FOREIGN KEY (\"p\") REFERENCES \"o\" (\"id\"))";

        var plan = await Plan(sql, "o");

        Assert.NotEmpty(plan);
        Assert.Contains(plan, text => text.Contains("ON DELETE CASCADE", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "an inline key stored under another ASCII case is the key the conversion refuses")]
    public async Task An_inline_key_folds_its_name()
    {
        var sql = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"p\" integer CONSTRAINT \"FK\" "
            + "REFERENCES \"o\" (\"id\"))";

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => Plan(sql, "o"));

        Assert.Contains("key 'fk'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("inline", refusal.Message, StringComparison.Ordinal);
    }
}
