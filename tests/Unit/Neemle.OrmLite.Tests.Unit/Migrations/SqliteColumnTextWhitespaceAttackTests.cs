using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (section 803.8 / 3.3): originating review ORML-282, pass FULL, round 2, block F4.
// HELD (section 803.8): routed to ORML-390 (the tokenizer uses Unicode character classes where SQLite uses ASCII ones); remove the Skip with its
// tests/unit-allowlist.txt line when it lands, and the test must then pass.
public sealed class SqliteColumnTextWhitespaceAttackTests
{
    private const string Held = "HELD (§803.8): ORML-390 owes a tokenizer that separates tokens on ASCII white space only and reads every non-ASCII character as part of a name.";

    [Fact(Skip = Held, DisplayName = "F4: a non-ASCII space inside a stored column definition is not a clause separator for SQLite, so no NOT NULL is reported there")]
    public void Non_ascii_space_hides_no_not_null_clause()
    {
        var table = SqliteSqlText.ParseTable("CREATE TABLE \"t\" (\"c\" integer\u00A0NOT NULL, \"z\" text)");

        ColumnParts parts;
        try
        {
            parts = SqliteColumnText.Split(table.Definitions[0], "column 'c' of table 't'");
        }
        catch (NotSupportedException)
        {
            return;
        }

        Assert.DoesNotContain(parts.Clauses, clause => clause.Kind == ColumnClauseKind.NotNull);
    }
}
