using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (section 803.8 / 3.3): originating review ORML-282, pass FULL, round 2, block F4.
// Landed with ORML-421: the tokenizer reads white space and names as SQLite does (the held test of ORML-390 is a normal test now).
public sealed class SqliteColumnTextWhitespaceAttackTests
{
    [Fact(DisplayName = "F4: a non-ASCII space inside a stored column definition is not a clause separator for SQLite, so no NOT NULL is reported there")]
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
