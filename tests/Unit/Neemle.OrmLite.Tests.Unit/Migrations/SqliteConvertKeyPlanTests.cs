using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-433, ORML-426 (design: F9 ADR 7d7cc616) on the Unit tier: the SQLite plan of a conversion of a key's delete
// action against a scripted catalogue (the stored text of the table). The rebuild itself runs on a real database in
// the Integration tier. A key the rewrite cannot write is refused by name while planning, before any statement.
public sealed class SqliteConvertKeyPlanTests
{
    private static string Table(string key) =>
        "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"p\" integer, CONSTRAINT \"fk\" FOREIGN KEY (\"p\") "
        + "REFERENCES \"o\" (\"id\") " + key + ")";

    private static RoutedCatalog Catalog(string? tableSql)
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
            return FakeDatabase.Rows(tableSql is null ? [] : [new (string, object?)[]
                { ("type", "table"), ("name", "t"), ("tbl_name", "t"), ("sql", tableSql) }]);
        };
        return catalog;
    }

    private static ConvertForeignKeyAction Convert(ReferentialAction target = ReferentialAction.Cascade) => new(
        "t", "fk", NodeList.Of([new ColumnRef("p")]), "o", NodeList.Of([new ColumnRef("id")]), target,
        ReferentialAction.NoAction, ReferentialAction.NoAction);

    private static async Task<List<string>> Plan(string? tableSql, Node operation)
    {
        var catalog = Catalog(tableSql);
        await using var connection = catalog.Connection();
        var planner = SqliteProvider.Instance.Planner;
        await using var unit = await planner.BeginUnitAsync(connection, [operation], CancellationToken.None);
        var planned = await unit.PlanAsync(
            operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    [Theory(DisplayName = "a key that says MATCH or DEFERRABLE is refused naming the table, the key and the clause")]
    [InlineData("MATCH FULL", "MATCH")]
    [InlineData("ON UPDATE CASCADE MATCH SIMPLE", "MATCH")]
    [InlineData("DEFERRABLE", "DEFERRABLE")]
    [InlineData("DEFERRABLE INITIALLY DEFERRED", "DEFERRABLE")]
    [InlineData("ON UPDATE CASCADE DEFERRABLE INITIALLY IMMEDIATE", "DEFERRABLE")]
    public async Task A_key_with_match_or_deferrable_is_refused(string clauses, string property)
    {
        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => Plan(Table(clauses), Convert()));

        Assert.Contains("table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("key 'fk'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("says " + property, refusal.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was executed", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a key that names no referenced column is still read for MATCH and DEFERRABLE")]
    [InlineData("MATCH FULL", "MATCH")]
    [InlineData("DEFERRABLE", "DEFERRABLE")]
    public async Task A_key_with_an_implicit_target_is_refused(string clauses, string property)
    {
        var sql = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"p\" integer, "
            + "CONSTRAINT \"fk\" FOREIGN KEY (\"p\") REFERENCES \"o\" " + clauses + ")";

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => Plan(sql, Convert()));

        Assert.Contains("says " + property, refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a key with SET DEFAULT on an action is refused naming the table and the key")]
    [InlineData("ON UPDATE SET DEFAULT")]
    [InlineData("ON DELETE SET DEFAULT")]
    public async Task A_key_with_set_default_is_refused(string clauses)
    {
        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => Plan(Table(clauses), Convert()));

        Assert.Contains("table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("key 'fk'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("SET DEFAULT", refusal.Message, StringComparison.Ordinal);
        Assert.IsType<NotSupportedException>(refusal.InnerException);
    }

    [Theory(DisplayName = "a key with no MATCH and no DEFERRABLE clause is plain: NOT DEFERRABLE is fine")]
    [InlineData("")]
    [InlineData("NOT DEFERRABLE")]
    [InlineData("ON UPDATE CASCADE NOT DEFERRABLE INITIALLY IMMEDIATE")]
    public async Task A_plain_key_converts_and_keeps_its_update_action(string clauses)
    {
        var plan = await Plan(Table(clauses), Convert());

        Assert.Contains(plan, text => text.Contains("ON DELETE CASCADE", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, text => text.Contains("MATCH", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "a key already at the target, or absent, plans nothing and refuses nothing")]
    [InlineData("MATCH FULL ON DELETE CASCADE", true)]
    [InlineData("DEFERRABLE ON DELETE CASCADE", true)]
    [InlineData("MATCH FULL", false)]
    public async Task A_conversion_that_changes_nothing_plans_nothing(string clauses, bool present)
    {
        var sql = present ? Table(clauses) : Table(clauses).Replace("\"fk\"", "\"other\"", StringComparison.Ordinal);

        Assert.Empty(await Plan(sql, Convert()));
        Assert.Empty(await Plan(null, Convert()));
    }
}
