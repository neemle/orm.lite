using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (section 803.8 / 3.3): originating review ORML-282, pass FULL, round 2, block F2.
public sealed class AlterColumnIndexReaderAttackTests
{
    private sealed record Column(string Name, string Type, bool NotNull = false, int Key = 0);

    private static readonly Column Id = new("id", "integer", true, 1);

    private static readonly Column[] Columns = [Id, new("c", "integer"), new("z", "text")];

    private const string TableSql = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer, \"z\" text)";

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

    private static AlterColumn ToText() => new("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

    [Theory(DisplayName = "F2: a type change of a column that an index key expression or partial predicate reads is refused before any statement")]
    [InlineData("CREATE UNIQUE INDEX \"ux\" ON \"t\" (\"z\") WHERE \"c\" > 5")]
    [InlineData("CREATE INDEX \"ix\" ON \"t\" ((\"c\" + 1))")]
    public async Task Index_reading_the_column_refuses_the_type_change(string indexSql)
    {
        var catalog = Catalog(TableSql, Columns, ("index", "ix", "t", indexSql));

        await Assert.ThrowsAnyAsync<Exception>(() => Plan(catalog, ToText()));
    }

    [Fact(DisplayName = "control: a plain index on the changed column is rebuilt with the table and the change plans")]
    public async Task Plain_index_on_the_column_plans()
    {
        var catalog = Catalog(TableSql, Columns, ("index", "ix", "t", "CREATE INDEX \"ix\" ON \"t\" (\"c\")"));

        Assert.NotEmpty(await Plan(catalog, ToText()));
    }

    [Fact(DisplayName = "control: a partial index that reads other columns only does not block the type change")]
    public async Task Partial_index_on_other_column_plans()
    {
        var catalog = Catalog(TableSql, Columns, ("index", "ix", "t", "CREATE INDEX \"ix\" ON \"t\" (\"z\") WHERE \"z\" IS NOT NULL"));

        Assert.NotEmpty(await Plan(catalog, ToText()));
    }
}
