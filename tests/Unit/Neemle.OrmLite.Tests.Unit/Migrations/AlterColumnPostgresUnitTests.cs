using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-282 on the Unit tier: the PostgreSQL unit reads the live column before the statement of a column change that
// states its current type, against a scripted catalogue. The real ALTER on a server is the Integration tier's.
public sealed class AlterColumnPostgresUnitTests
{
    private static RoutedCatalog Catalog(params (string Name, string Type)[] columns) => new(text =>
        text.Contains("pg_attribute", StringComparison.Ordinal) && columns.Length > 0
            ? Doubles.FakeDatabase.Rows(columns.Select((c, i) => new (string, object?)[]
                { ("attnum", (short)(i + 1)), ("attname", c.Name), ("t", c.Type), ("notnull", false) }).ToArray())
            : null);

    private static async Task<List<string>> Plan(RoutedCatalog catalog, Node operation)
    {
        await using var connection = catalog.Connection();
        await using var unit = await PostgresProvider.Instance.Planner!.BeginUnitAsync(connection, [operation], CancellationToken.None);
        var planned = await unit.PlanAsync(operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        await unit.VerifyAsync(new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    [Theory(DisplayName = "the live type of the column must be the type the migration states, in the catalogue's own spelling")]
    [InlineData("integer", ColumnType.Int32, 0, 0, ColumnType.Text)]
    [InlineData("bigint", ColumnType.Int64, 0, 0, ColumnType.Text)]
    [InlineData("uuid", ColumnType.Uuid, 0, 0, ColumnType.Text)]
    [InlineData("numeric(12,2)", ColumnType.Decimal, 12, 2, ColumnType.Decimal)]
    public async Task The_guard_passes_and_the_alter_is_the_one_statement(string live, ColumnType kind, int precision, int scale, ColumnType to)
    {
        var change = new AlterColumn("t", "c", new TypeRef(kind, precision, scale), new TypeRef(to, to == ColumnType.Decimal ? 14 : 0, to == ColumnType.Decimal ? 2 : 0));
        var catalog = Catalog(("id", "integer"), ("c", live));

        var plan = await Plan(catalog, change);

        Assert.Single(plan);
        Assert.StartsWith("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DATA TYPE ", plan[0], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a stale stated type fails the unit by naming the table, the column, the live type and the stated type, before the statement")]
    public async Task Stale_from()
    {
        var change = new AlterColumn("orders", "qty", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64));

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(("qty", "text")), change));

        Assert.Contains("orders", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("qty", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("text", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("integer", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a numeric column with other digits than the migration states is stale")]
    public async Task Stale_decimal()
    {
        var change = new AlterColumn("t", "c", new TypeRef(ColumnType.Decimal, 12, 2), new TypeRef(ColumnType.Decimal, 14, 2));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(("c", "numeric(10,2)")), change));
    }

    [Fact(DisplayName = "a missing column and a missing table fail the unit by name")]
    public async Task Missing_column_and_table()
    {
        var change = new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64));

        Assert.Contains("column 'c' of table 't' does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(
            () => Plan(Catalog(("other", "integer")), change))).Message, StringComparison.Ordinal);
        Assert.Contains("column 'c' of table 't' does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(
            () => Plan(Catalog(), change))).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a change that states no type reads nothing from the catalogue")]
    public async Task No_from_reads_nothing()
    {
        var catalog = Catalog();

        var plan = await Plan(catalog, new AlterColumn("t", "c", Nullable: false));

        Assert.Equal(["ALTER TABLE \"t\" ALTER COLUMN \"c\" SET NOT NULL"], plan);
        Assert.Empty(catalog.Executed);
    }

    [Fact(DisplayName = "every other operation is compiled as before, and a script holding a column change is guarded member by member")]
    public async Task Other_operations_and_scripts()
    {
        var catalog = Catalog(("c", "integer"));
        var change = new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64));

        Assert.Equal(["DROP INDEX IF EXISTS \"ix\""], await Plan(catalog, new DropIndex("ix")));
        Assert.Empty(catalog.Executed);
        var scripted = await Plan(catalog, new Script([change, change with { To = new TypeRef(ColumnType.Text) }]));

        Assert.Equal(2, scripted.Count);
        Assert.Equal(4, catalog.Executed.Count);
    }

    [Fact(DisplayName = "the column of an AddColumn earlier in the same unit is seen, because the catalogue is read when the change is planned")]
    public async Task Add_then_alter()
    {
        var catalog = Catalog(("id", "integer"));
        var add = new AddColumn("t", new ColumnDef("n", new TypeRef(ColumnType.Int32)));
        var alter = new AlterColumn("t", "n", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64));
        await using var connection = catalog.Connection();
        await using var unit = await PostgresProvider.Instance.Planner!.BeginUnitAsync(connection, [add, alter], CancellationToken.None);
        var tx = new RoutedCatalog.Transaction(connection);

        await unit.PlanAsync(add, tx, CancellationToken.None);
        Assert.Empty(catalog.Executed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => unit.PlanAsync(alter, tx, CancellationToken.None));
        catalog.Route = new Func<string, DataTable?>(text => text.Contains("pg_attribute", StringComparison.Ordinal)
            ? Doubles.FakeDatabase.Rows(
                [("attnum", (short)1), ("attname", "id"), ("t", "integer"), ("notnull", false)],
                [("attnum", (short)2), ("attname", "n"), ("t", "integer"), ("notnull", false)])
            : null);

        Assert.Single(await unit.PlanAsync(alter, tx, CancellationToken.None));
    }
}
