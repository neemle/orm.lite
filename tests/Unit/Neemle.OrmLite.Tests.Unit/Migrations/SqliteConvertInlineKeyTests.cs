using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (803.8): ORML-418, FULL, round 1. A key a column declares inline with a name (CONSTRAINT fk REFERENCES
// ...) is a key the schema observation names and PostgreSQL converts, but the table rebuild replaces only table-level
// FOREIGN KEY definitions. The conversion must not plan nothing and be recorded as applied: it refuses the key by name.
public sealed class SqliteConvertInlineKeyTests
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

    private static async Task<List<string>> Plan(
        string tableSql, string target, string referencedColumn = "id",
        ReferentialAction action = ReferentialAction.Cascade)
    {
        Node operation = new ConvertForeignKeyAction(
            "t", "fk", NodeList.Of([new ColumnRef("p")]), target, NodeList.Of([new ColumnRef(referencedColumn)]),
            action, ReferentialAction.NoAction, ReferentialAction.NoAction);
        var catalog = Catalog(tableSql);
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner.BeginUnitAsync(
            connection, [operation], CancellationToken.None);
        var planned = await unit.PlanAsync(
            operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    private static string Key(string references) =>
        "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"p\" integer, CONSTRAINT \"fk\" FOREIGN KEY (\"p\") "
        + "REFERENCES " + references + ")";

    [Fact(DisplayName = "a named key declared inline on a column is refused by name, not skipped")]
    public async Task An_inline_named_key_is_refused()
    {
        var sql = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"p\" integer CONSTRAINT \"fk\" "
            + "REFERENCES \"o\" (\"id\"))";

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => Plan(sql, "o"));

        Assert.Contains("table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("key 'fk'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("inline", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a table-level key is still converted and an absent key is still left alone")]
    public async Task The_table_level_key_and_the_absent_key_are_unchanged()
    {
        Assert.NotEmpty(await Plan(Key("\"o\" (\"id\")"), "o"));
        Assert.Empty(await Plan(Key("\"o\" (\"id\")").Replace("\"fk\"", "\"other\"", StringComparison.Ordinal), "o"));
    }

    [Fact(DisplayName = "an inline key with ON DELETE SET DEFAULT is refused by name, not read as the target")]
    public async Task An_inline_set_default_key_is_refused()
    {
        var sql = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"p\" integer CONSTRAINT \"fk\" "
            + "REFERENCES \"o\" (\"id\") ON DELETE SET DEFAULT)";

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => Plan(sql, "o"));

        Assert.Contains("key 'fk'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an inline key with ON DELETE SET DEFAULT is refused for the NO ACTION target too")]
    public async Task An_inline_set_default_key_is_refused_for_the_no_action_target()
    {
        var sql = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"p\" integer CONSTRAINT \"fk\" "
            + "REFERENCES \"o\" (\"id\") ON DELETE SET DEFAULT)";

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(
            () => Plan(sql, "o", action: ReferentialAction.NoAction));

        Assert.Contains("key 'fk'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the action of a following inline key on the same column is not this key's delete action")]
    public async Task The_next_inline_key_is_not_read_as_the_delete_action()
    {
        var sql = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"p\" integer CONSTRAINT \"fk\" "
            + "REFERENCES \"o\" (\"id\") CONSTRAINT \"fk2\" REFERENCES \"o\" (\"id\") ON DELETE CASCADE)";

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => Plan(sql, "o"));

        Assert.Contains("key 'fk'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an inline key with no ON DELETE clause is at the NO ACTION target and refuses nothing")]
    public async Task An_inline_key_without_a_delete_clause_is_at_the_no_action_target()
    {
        var sql = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"p\" integer CONSTRAINT \"fk\" "
            + "REFERENCES \"o\" (\"id\"))";

        Assert.Empty(await Plan(sql, "o", action: ReferentialAction.NoAction));
    }
}
