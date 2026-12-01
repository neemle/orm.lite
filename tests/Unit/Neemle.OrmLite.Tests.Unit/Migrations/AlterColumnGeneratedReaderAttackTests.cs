using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (section 803.8 / 3.3): originating review ORML-282, pass FULL, round 2, block F1.
public sealed class AlterColumnGeneratedReaderAttackTests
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

    private static AlterColumn ToText() => new("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

    [Fact(DisplayName = "F1: a type change of a column that a generated column of another column reads is refused before any statement")]
    public async Task Generated_reader_refuses_the_type_change()
    {
        var catalog = Catalog(
            "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer, \"b\" integer GENERATED ALWAYS AS (\"c\" > 5) VIRTUAL, \"z\" text)",
            [Id, new("c", "integer"), new("b", "integer", Hidden: 2), new("z", "text")]);

        await Assert.ThrowsAnyAsync<Exception>(() => Plan(catalog, ToText()));
    }

    [Fact(DisplayName = "control: a generated column that reads only other columns does not block the type change")]
    public async Task Unrelated_generated_column_does_not_block()
    {
        var catalog = Catalog(
            "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer, \"b\" text GENERATED ALWAYS AS (\"z\" || 'x') VIRTUAL, \"z\" text)",
            [Id, new("c", "integer"), new("b", "text", Hidden: 2), new("z", "text")]);

        Assert.NotEmpty(await Plan(catalog, ToText()));
    }
}
