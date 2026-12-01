using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (section 803.8 / 3.3): originating review ORML-282, pass FULL, round 2, block F3.
public sealed class AlterColumnScriptChainAttackTests
{
    private sealed record Column(string Name, string Type, bool NotNull = false, int Key = 0, int Hidden = 0);

    private static readonly Column Id = new("id", "integer", true, 1);

    private static RoutedCatalog Catalog(string tableSql, Column[] columns)
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = text =>
        {
            if (text.Contains("table_xinfo", StringComparison.Ordinal))
                return Doubles.FakeDatabase.Rows(columns.Select((c, i) => new (string, object?)[]
                {
                    ("cid", (long)i), ("name", c.Name), ("type", c.Type), ("notnull", c.NotNull ? 1L : 0L), ("dflt_value", null),
                    ("pk", (long)c.Key), ("hidden", (long)c.Hidden),
                }).ToArray());
            if (!text.Contains("sqlite_schema", StringComparison.Ordinal)) return null;
            return Doubles.FakeDatabase.Rows(new[] { new (string, object?)[] { ("type", "table"), ("name", "t"), ("tbl_name", "t"), ("sql", tableSql) } });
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

    private static string Table(string column) => "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, " + column + ", \"z\" text)";

    [Fact(DisplayName = "F3: two changes of one column in a script: the second rebuild starts from the first one's result, so the NOT NULL survives")]
    public async Task Second_rebuild_keeps_the_first_not_null()
    {
        var catalog = Catalog(Table("\"c\" integer"), [Id, new("c", "integer"), new("z", "text")]);
        var script = new Script([new AlterColumn("t", "c", Nullable: false), new AlterColumn("t", "c", Default: new IntLit(1))]);

        List<string> plan;
        try
        {
            plan = await Plan(catalog, script);
        }
        catch (Exception refusal) when (refusal is NotSupportedException or InvalidOperationException)
        {
            return;
        }

        var creates = plan.Where(p => p.StartsWith("CREATE TABLE", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, creates.Count);
        Assert.Contains("\"c\" integer NOT NULL DEFAULT 1", creates[1], StringComparison.Ordinal);
    }
}
