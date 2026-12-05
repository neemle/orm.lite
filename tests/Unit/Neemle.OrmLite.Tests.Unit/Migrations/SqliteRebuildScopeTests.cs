using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-442 and ORML-390 over a scripted catalogue: a rebuild takes apart and puts back the indexes and triggers of the
// table it rebuilds and of no other (SQLite folds the case of ASCII letters only, so "é" and "É" are two tables),
// and a rebuild whose stored definition and catalogue do not name the same columns is refused by name before any
// statement is planned.
public sealed class SqliteRebuildScopeTests
{
    private const string Columns = "(id INTEGER PRIMARY KEY, v INTEGER, w TEXT)";

    private sealed record Column(string Name, string Type, int Key);

    private sealed record Stored(string Type, string Name, string Table, string Sql);

    private static readonly Column[] Own = [new("id", "integer", 1), new("v", "integer", 0), new("w", "text", 0)];

    private static RoutedCatalog Catalog(Column[] columns, params Stored[] objects)
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = text =>
        {
            if (text.Contains("table_xinfo", StringComparison.Ordinal))
                return FakeDatabase.Rows(columns.Select((c, i) => new (string, object?)[]
                {
                    ("cid", (long)i), ("name", c.Name), ("type", c.Type), ("notnull", 0L),
                    ("dflt_value", null), ("pk", (long)c.Key), ("hidden", 0L),
                }).ToArray());
            if (!text.Contains("sqlite_schema", StringComparison.Ordinal)) return null;
            return FakeDatabase.Rows(objects.Select(o => new (string, object?)[]
                { ("type", o.Type), ("name", o.Name), ("tbl_name", o.Table), ("sql", o.Sql) }).ToArray());
        };
        return catalog;
    }

    private static async Task<List<string>> Plan(RoutedCatalog catalog, Node operation)
    {
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner
            .BeginUnitAsync(connection, [operation], CancellationToken.None);
        var transaction = new RoutedCatalog.Transaction(connection);
        var planned = await unit.PlanAsync(operation, transaction, CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    private static RoutedCatalog Twins(bool upperFirst, params Stored[] more)
    {
        Stored[] tables =
        [
            new("table", "é", "é", "CREATE TABLE \"é\" " + Columns),
            new("table", "É", "É", "CREATE TABLE \"É\" " + Columns),
        ];
        Stored[] objects =
        [
            new("index", "ix_lo", "é", "CREATE INDEX ix_lo ON \"é\"(w)"),
            new("index", "ix_up", "É", "CREATE INDEX ix_up ON \"É\"(w)"),
            new("trigger", "tr_lo", "é", "CREATE TRIGGER tr_lo AFTER INSERT ON \"é\" BEGIN SELECT 1; END"),
            new("trigger", "tr_up", "É", "CREATE TRIGGER tr_up AFTER INSERT ON \"É\" BEGIN SELECT 1; END"),
        ];
        return Catalog(Own, [.. upperFirst ? Enumerable.Reverse(tables) : tables, .. objects, .. more]);
    }

    private static Stored View(string name, string table) =>
        new("view", name, table, $"CREATE VIEW {name} AS SELECT id FROM \"{table}\" WHERE v > 3");

    private static AlterColumn ToText() =>
        new("É", "v", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

    [Theory(DisplayName = "a rebuild of the table É puts back the index and trigger of É and of no other table")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_rebuild_takes_apart_its_own_objects_only(bool upperFirst)
    {
        var plan = await Plan(Twins(upperFirst), new AlterColumn("É", "v", Nullable: false));

        Assert.Contains(plan, p => p.StartsWith("CREATE INDEX ix_up", StringComparison.Ordinal));
        Assert.Contains(plan, p => p.StartsWith("CREATE TRIGGER tr_up", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, p => p.Contains("ix_lo", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, p => p.Contains("tr_lo", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "a view of é is no reader of the table É that a type change rebuilds, and a view of É is")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_reader_scan_reads_the_rebuilt_table(bool upperFirst)
    {
        Assert.NotEmpty(await Plan(Twins(upperFirst, View("v_lo", "é")), ToText()));

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(
            () => Plan(Twins(upperFirst, View("v_up", "É")), ToText()));

        Assert.Contains("the view 'v_up'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a rebuild of a table whose catalogue lists a column the definition does not name is refused")]
    public async Task A_column_of_the_catalogue_that_the_definition_lacks_is_refused()
    {
        var catalog = Catalog(
            [.. Own, new("ghost", "text", 0), new("spook", "text", 0)],
            new Stored("table", "t", "t", "CREATE TABLE \"t\" " + Columns));

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Plan(catalog, new AlterColumn("t", "v", Nullable: false)));

        Assert.Contains("table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'ghost', 'spook'", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("INTEGER PRIMARY KEY", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a definition naming a column the catalogue does not list loses no value, so it is rebuilt")]
    public async Task A_column_of_the_definition_that_the_catalogue_lacks_loses_nothing()
    {
        var catalog = Catalog(Own[..2], new Stored("table", "t", "t", "CREATE TABLE \"t\" " + Columns));

        var plan = await Plan(catalog, new AlterColumn("t", "v", Nullable: false));

        Assert.Contains(plan, p => p.StartsWith("INSERT INTO", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a definition and a catalogue that name the same columns, in another ASCII case, are rebuilt")]
    public async Task The_same_columns_in_another_ascii_case_are_rebuilt()
    {
        var catalog = Catalog(
            [new("ID", "integer", 1), new("V", "integer", 0), new("W", "text", 0)],
            new Stored("table", "t", "t", "CREATE TABLE \"t\" " + Columns));

        var plan = await Plan(catalog, new AlterColumn("t", "v", Nullable: false));

        Assert.Contains(plan, p => p.StartsWith("INSERT INTO", StringComparison.Ordinal));
    }
}
