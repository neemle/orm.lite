using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (803.8): ORML-418, FULL, round 1. The scan for MATCH and DEFERRABLE reads the clauses of a key, not the
// names it references: a referenced column or table that SQLite lets a name be (MATCH is one; DEFERRABLE is not) is no
// clause, a quoted name is never a keyword, and a comment is no text of the key.
public sealed class SqliteConvertKeyScanTests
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

    private static string Key(string references) =>
        "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"p\" integer, CONSTRAINT \"fk\" FOREIGN KEY (\"p\") "
        + "REFERENCES " + references + ")";

    [Fact(DisplayName = "a referenced column named match (SQLite takes the word as a name) is not a MATCH clause")]
    public async Task A_referenced_column_named_match_is_no_clause()
    {
        var plan = await Plan(Key("\"o\" (match)"), "o", "match");

        Assert.Contains(plan, text => text.Contains("ON DELETE CASCADE", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a referenced table named match is not a MATCH clause")]
    public async Task A_referenced_table_named_match_is_no_clause()
    {
        var plan = await Plan(Key("match (\"id\") ON DELETE SET NULL"), "match");

        Assert.Contains(plan, text => text.Contains("ON DELETE CASCADE", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a quoted match is not a MATCH clause and a comment is no text of the key")]
    public async Task A_quoted_name_and_a_comment_are_no_clause()
    {
        Assert.NotEmpty(await Plan(Key("\"o\" (\"match\")"), "o", "match"));
        Assert.NotEmpty(await Plan(Key("\"o\" (\"id\") /* MATCH FULL */ -- DEFERRABLE\n"), "o"));
    }
}
