using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-282 on the Unit tier: the SQLite plan of a column change against a scripted catalogue (what the catalogue says
// is the stored text of the table and its columns). The rebuild itself runs on a real database in the Integration tier.
public sealed class AlterColumnSqlitePlanTests
{
    private sealed record Column(string Name, string Type, bool NotNull = false, int Key = 0, int Hidden = 0);

    private static RoutedCatalog Catalog(string tableSql, Column[] columns, params (string Type, string Name, string Table, string Sql)[] more)
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = Route(tableSql, columns, more);
        return catalog;
    }

    private static Func<string, DataTable?> Route(string tableSql, Column[] columns, (string Type, string Name, string Table, string Sql)[] more) => text =>
    {
        if (text.Contains("table_xinfo", StringComparison.Ordinal))
            return columns.Length == 0 ? null : Doubles.FakeDatabase.Rows(columns.Select((c, i) => new (string, object?)[]
            {
                ("cid", (long)i), ("name", c.Name), ("type", c.Type), ("notnull", c.NotNull ? 1L : 0L), ("dflt_value", null),
                ("pk", (long)c.Key), ("hidden", (long)c.Hidden),
            }).ToArray());
        if (!text.Contains("sqlite_schema", StringComparison.Ordinal)) return null;
        var rows = new List<(string Type, string Name, string Table, string Sql)> { ("table", "t", "t", tableSql) };
        rows.AddRange(more);
        return Doubles.FakeDatabase.Rows(rows.Select(r => new (string, object?)[]
            { ("type", r.Type), ("name", r.Name), ("tbl_name", r.Table), ("sql", r.Sql) }).ToArray());
    };

    private static readonly Column Id = new("id", "integer", true, 1);

    private static readonly Column Other = new("z", "text");

    private static string Table(string column) => "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, " + column + ", \"z\" text)";

    private static async Task<List<string>> Plan(RoutedCatalog catalog, Node operation)
    {
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner.BeginUnitAsync(connection, [operation], CancellationToken.None);
        var planned = await unit.PlanAsync(operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    private static AlterColumn NotNull() => new("t", "c", Nullable: false);

    [Fact(DisplayName = "a rule on a column is one rebuild: the copy is created with the edited text, rows are copied, the old table is dropped and the copy renamed")]
    public async Task One_rebuild()
    {
        var catalog = Catalog(Table("\"c\" integer"), [Id, new("c", "integer"), Other]);

        var plan = await Plan(catalog, NotNull());

        Assert.Equal(
            [
                "CREATE TABLE \"t__orm_rebuild\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer NOT NULL, \"z\" text)",
                "INSERT INTO \"t__orm_rebuild\" (\"id\", \"c\", \"z\") SELECT \"id\", \"c\", \"z\" FROM \"t\"",
                "DROP TABLE IF EXISTS \"t\"",
                "ALTER TABLE \"t__orm_rebuild\" RENAME TO \"t\"",
            ],
            plan);
    }

    [Fact(DisplayName = "a unit that holds the change switches foreign key enforcement off before anything is planned, even when the plan turns out empty")]
    public async Task Enforcement_is_off()
    {
        var catalog = Catalog(Table("\"c\" integer NOT NULL"), [Id, new("c", "integer", true), Other]);

        var plan = await Plan(catalog, NotNull());

        Assert.Empty(plan);
        Assert.Equal("PRAGMA foreign_keys = OFF", catalog.Executed[0]);
    }

    [Theory(DisplayName = "a change that alters no stored text plans nothing and copies nothing")]
    [InlineData("\"c\" integer", "Int32", "Int64")]
    [InlineData("\"c\" text", "Uuid", "Text")]
    public async Task Empty_plans(string column, string from, string to)
    {
        var catalog = Catalog(Table(column), [Id, new("c", column.Contains("integer", StringComparison.Ordinal) ? "integer" : "text"), Other]);
        var change = new AlterColumn("t", "c", new TypeRef(Enum.Parse<ColumnType>(from)), new TypeRef(Enum.Parse<ColumnType>(to)));

        Assert.Empty(await Plan(catalog, change));
    }

    [Fact(DisplayName = "a default already as asked, a drop of a default that is absent and a rule already as asked plan nothing")]
    public async Task Already_as_asked()
    {
        var catalog = Catalog(Table("\"c\" integer NOT NULL DEFAULT 0"), [Id, new("c", "integer", true), Other]);

        Assert.Empty(await Plan(catalog, new AlterColumn("t", "c", Default: new IntLit(0), Nullable: false)));
        Assert.Empty(await Plan(Catalog(Table("\"c\" integer"), [Id, new("c", "integer"), Other]), new AlterColumn("t", "c", DropDefault: true, Nullable: true)));
    }

    [Fact(DisplayName = "each facet edits only its own clause of the column and every other definition stays as stored")]
    public async Task Facets()
    {
        var catalog = Catalog(Table("\"c\" integer UNIQUE NOT NULL DEFAULT 1"), [Id, new("c", "integer", true), Other]);

        Assert.Contains("\"c\" integer UNIQUE NOT NULL DEFAULT 2,", (await Plan(catalog, new AlterColumn("t", "c", Default: new IntLit(2))))[0], StringComparison.Ordinal);
        Assert.Contains("\"c\" integer UNIQUE NOT NULL,", (await Plan(catalog, new AlterColumn("t", "c", DropDefault: true)))[0], StringComparison.Ordinal);
        Assert.Contains("\"c\" integer UNIQUE DEFAULT 1,", (await Plan(catalog, new AlterColumn("t", "c", Nullable: true)))[0], StringComparison.Ordinal);
        Assert.Contains("\"c\" real UNIQUE NOT NULL DEFAULT 1,", (await Plan(catalog, new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Double))))[0], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an integer column made decimal gets the two decimal clauses, and a widening rewrites their arguments")]
    public async Task Decimal_clauses()
    {
        var made = await Plan(
            Catalog(Table("\"c\" integer"), [Id, new("c", "integer"), Other]),
            new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Decimal, 12, 2)));
        var widened = await Plan(
            Catalog(Table("\"c\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"c\", 12, 2)) DEFAULT 0"), [Id, new("c", "text"), Other]),
            new AlterColumn("t", "c", new TypeRef(ColumnType.Decimal, 12, 2), new TypeRef(ColumnType.Decimal, 14, 4)));

        Assert.Contains("\"c\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"c\", 12, 2)),", made[0], StringComparison.Ordinal);
        Assert.Contains("\"c\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"c\", 14, 4)) DEFAULT 0,", widened[0], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the indexes, the view and the trigger of the table are dropped before the rebuild where SQLite needs it and restored from their stored text after it")]
    public async Task Objects_are_restored()
    {
        var index = ("index", "ix_c", "t", "CREATE INDEX \"ix_c\" ON \"t\" (\"c\")");
        var view = ("view", "v", "v", "CREATE VIEW \"v\" AS SELECT \"c\" FROM \"t\"");
        var trigger = ("trigger", "tr", "t", "CREATE TRIGGER \"tr\" AFTER INSERT ON \"t\" BEGIN SELECT 1; END");
        var catalog = Catalog(Table("\"c\" integer"), [Id, new("c", "integer"), Other], index, view, trigger);

        var plan = await Plan(catalog, NotNull());

        Assert.True(plan.IndexOf("DROP VIEW IF EXISTS \"v\"") < plan.FindIndex(p => p.StartsWith("DROP TABLE", StringComparison.Ordinal)));
        var rename = plan.FindIndex(p => p.StartsWith("ALTER TABLE", StringComparison.Ordinal));
        Assert.True(plan.IndexOf(index.Item4) > rename);
        Assert.True(plan.IndexOf(view.Item4) > rename);
        Assert.True(plan.IndexOf(trigger.Item4) > rename);
    }

    [Fact(DisplayName = "an AddColumn and an AlterColumn of the new column in one unit: the second is planned against what the first left")]
    public async Task Add_then_alter_in_one_unit()
    {
        var alter = new AlterColumn("t", "n", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64), Default: new IntLit(0));
        var add = new AddColumn("t", new ColumnDef("n", new TypeRef(ColumnType.Int32)));
        var catalog = Catalog(Table("\"c\" integer"), [Id, new("c", "integer"), Other]);
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner.BeginUnitAsync(connection, [add, alter], CancellationToken.None);
        var tx = new RoutedCatalog.Transaction(connection);

        var added = await unit.PlanAsync(add, tx, CancellationToken.None);
        catalog.Route = Route(
            "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer, \"n\" integer, \"z\" text)",
            [Id, new("c", "integer"), new("n", "integer"), Other], []);
        var altered = await unit.PlanAsync(alter, tx, CancellationToken.None);

        Assert.Contains("ADD COLUMN \"n\" integer", Assert.Single(added).Text, StringComparison.Ordinal);
        Assert.Contains("\"n\" integer DEFAULT 0,", altered[0].Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a column change inside a script is refused, and the other members of a script are planned one by one")]
    public async Task Script_member()
    {
        var catalog = Catalog(Table("\"c\" integer"), [Id, new("c", "integer"), Other]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(catalog, new Script([NotNull()])));
        Assert.NotEmpty(await Plan(catalog, new Script([new DropIndex("ix")])));
    }

    [Fact(DisplayName = "a primary key column, a generated column, a missing column and a missing table are refused by name before a statement")]
    public async Task Refusals()
    {
        var change = new AlterColumn("t", "c", Nullable: true);

        Assert.Contains("primary key", (await Assert.ThrowsAsync<NotSupportedException>(() => Plan(
            Catalog(Table("\"c\" integer"), [Id with { Name = "c" }]), change))).Message, StringComparison.Ordinal);
        Assert.Contains("generated", (await Assert.ThrowsAsync<NotSupportedException>(() => Plan(
            Catalog(Table("\"c\" integer"), [Id, new("c", "integer", Hidden: 3)]), change))).Message, StringComparison.Ordinal);
        Assert.Contains("column 'c' of table 't' does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(
            Catalog(Table("\"d\" integer"), [Id, new("d", "integer")]), change))).Message, StringComparison.Ordinal);
        Assert.Contains("table 't' does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(
            Catalog(Table("\"c\" integer"), []), change))).Message, StringComparison.Ordinal);
        Assert.Contains("FOO", (await Assert.ThrowsAsync<NotSupportedException>(() => Plan(
            Catalog(Table("\"c\" integer NOT NULL FOO"), [Id, new("c", "integer", true)]), change))).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a stale stated type is refused by the stored declaration and by the decimal clauses, naming column and table")]
    public async Task Stale_from()
    {
        var stale = new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64));
        var decimals = new AlterColumn("t", "c", new TypeRef(ColumnType.Decimal, 12, 2), new TypeRef(ColumnType.Decimal, 14, 2));

        var type = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(Table("\"c\" text"), [Id, new("c", "text"), Other]), stale));
        var arguments = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(
            Catalog(Table("\"c\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"c\", 10, 2))"), [Id, new("c", "text"), Other]), decimals));

        Assert.Contains("column 'c' of table 't'", type.Message, StringComparison.Ordinal);
        Assert.Contains("nothing was changed", arguments.Message, StringComparison.Ordinal);
    }
}
