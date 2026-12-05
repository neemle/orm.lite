using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-442 and ORML-390 over a scripted catalogue: a rebuild takes apart and puts back the indexes and triggers of the table it
// rebuilds and of no other (SQLite folds the case of ASCII letters only, so "é" and "É" are two tables), and a rebuild whose
// stored definition and catalogue do not name the same columns is refused by name before any statement is planned.
public sealed class SqliteRebuildScopeTests
{
    private const string Columns = "(id INTEGER PRIMARY KEY, v INTEGER, w TEXT)";

    private static readonly (string Name, string Type, int Key)[] Stored = [("id", "integer", 1), ("v", "integer", 0), ("w", "text", 0)];

    private static RoutedCatalog Catalog((string Name, string Type, int Key)[] columns, params (string Type, string Name, string Table, string Sql)[] objects)
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = text =>
        {
            if (text.Contains("table_xinfo", StringComparison.Ordinal))
                return FakeDatabase.Rows(columns.Select((c, i) => new (string, object?)[]
                {
                    ("cid", (long)i), ("name", c.Name), ("type", c.Type), ("notnull", 0L), ("dflt_value", null), ("pk", (long)c.Key), ("hidden", 0L),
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
        await using var unit = await SqliteProvider.Instance.Planner.BeginUnitAsync(connection, [operation], CancellationToken.None);
        var planned = await unit.PlanAsync(operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    private static RoutedCatalog Twins(bool upperFirst, params (string Type, string Name, string Table, string Sql)[] more)
    {
        (string, string, string, string)[] tables =
        [
            ("table", "é", "é", "CREATE TABLE \"é\" " + Columns),
            ("table", "É", "É", "CREATE TABLE \"É\" " + Columns),
        ];
        (string, string, string, string)[] own =
        [
            ("index", "ix_lo", "é", "CREATE INDEX ix_lo ON \"é\"(w)"),
            ("index", "ix_up", "É", "CREATE INDEX ix_up ON \"É\"(w)"),
            ("trigger", "tr_lo", "é", "CREATE TRIGGER tr_lo AFTER INSERT ON \"é\" BEGIN SELECT 1; END"),
            ("trigger", "tr_up", "É", "CREATE TRIGGER tr_up AFTER INSERT ON \"É\" BEGIN SELECT 1; END"),
        ];
        return Catalog(Stored, [.. (upperFirst ? Enumerable.Reverse(tables) : tables), .. own, .. more]);
    }

    [Theory(DisplayName = "a rebuild of the table \"É\" puts back the index and the trigger of \"É\" and of no other table, in both declared orders")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_rebuild_takes_apart_its_own_objects_only(bool upperFirst)
    {
        var plan = await Plan(Twins(upperFirst), new AlterColumn("É", "v", Nullable: false));

        Assert.Contains(plan, p => p.StartsWith("CREATE INDEX ix_up", StringComparison.Ordinal));
        Assert.Contains(plan, p => p.StartsWith("CREATE TRIGGER tr_up", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, p => p.Contains("ix_lo", StringComparison.Ordinal) || p.Contains("tr_lo", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "a view of the table \"é\" is no reader of the table \"É\" that a type change rebuilds, and a view of \"É\" is, in both declared orders")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_reader_scan_reads_the_rebuilt_table(bool upperFirst)
    {
        var change = new AlterColumn("É", "v", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

        Assert.NotEmpty(await Plan(Twins(upperFirst, ("view", "v_lo", "é", "CREATE VIEW v_lo AS SELECT id FROM \"é\" WHERE v > 3")), change));
        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() =>
            Plan(Twins(upperFirst, ("view", "v_up", "É", "CREATE VIEW v_up AS SELECT id FROM \"É\" WHERE v > 3")), change));
        Assert.Contains("the view 'v_up'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a rebuild of a table whose catalogue lists a column the stored definition does not name is refused by that name, and plans nothing")]
    public async Task A_column_of_the_catalogue_that_the_definition_lacks_is_refused()
    {
        var catalog = Catalog(
            [.. Stored, ("ghost", "text", 0)],
            ("table", "t", "t", "CREATE TABLE \"t\" " + Columns));

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(catalog, new AlterColumn("t", "v", Nullable: false)));

        Assert.Contains("table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'ghost'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("columns the definition names that the catalogue does not list: none", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("INTEGER PRIMARY KEY", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a rebuild of a table whose stored definition names a column the catalogue does not list is refused by that name")]
    public async Task A_column_of_the_definition_that_the_catalogue_lacks_is_refused()
    {
        var catalog = Catalog(
            Stored[..2],
            ("table", "t", "t", "CREATE TABLE \"t\" " + Columns));

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(catalog, new AlterColumn("t", "v", Nullable: false)));

        Assert.Contains("columns the catalogue lists that the definition does not name: none", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'w'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a definition and a catalogue that name the same columns, in another ASCII case, are rebuilt")]
    public async Task The_same_columns_in_another_ascii_case_are_rebuilt()
    {
        var catalog = Catalog(
            [("ID", "integer", 1), ("V", "integer", 0), ("W", "text", 0)],
            ("table", "t", "t", "CREATE TABLE \"t\" " + Columns));

        var plan = await Plan(catalog, new AlterColumn("t", "v", Nullable: false));

        Assert.Contains(plan, p => p.StartsWith("INSERT INTO", StringComparison.Ordinal));
    }
}
