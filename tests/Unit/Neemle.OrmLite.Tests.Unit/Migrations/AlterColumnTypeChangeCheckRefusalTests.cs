using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-394 (finding L3): the refusal of a SQLite type change over a rule of the column's own, on the splitter, with the
// edges the reproducing test does not reach.
public sealed class AlterColumnTypeChangeCheckRefusalTests
{
    private static string Edit(string column, AlterColumn change)
    {
        var table = SqliteSqlText.ParseTable("CREATE TABLE \"t\" (" + column + ", \"other\" text)");
        return SqliteColumnText.Edit(table.Definitions[0], change, SqliteProvider.Instance, "column 'c' of table 't'");
    }

    private static readonly AlterColumn ToText = new("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

    [Fact(DisplayName = "the refusal names the column and the way out, and does not repeat a stored default value")]
    public void Refusal_does_not_echo_the_stored_text()
    {
        var refusal = Assert.Throws<NotSupportedException>(() => Edit("\"c\" integer CHECK (\"c\" > 10) DEFAULT 'secret-token'", ToText));

        Assert.Contains("column 'c' of table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("CHECK", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-token", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("> 10", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a named rule, and a rule next to the decimal rules the library wrote, are refused on a type change too")]
    public void Named_and_mixed_rules_are_refused()
    {
        Assert.Throws<NotSupportedException>(() => Edit("\"c\" integer CONSTRAINT big CHECK (\"c\" > 10)", ToText));
        Assert.Throws<NotSupportedException>(() => Edit(
            "\"c\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"c\", 12, 2)) CHECK (\"c\" > 0)",
            new AlterColumn("t", "c", new TypeRef(ColumnType.Decimal, 12, 2), new TypeRef(ColumnType.Decimal, 14, 2))));
    }

    [Fact(DisplayName = "a rule of the column's own stays through every change that is not a type change, and the library's decimal rules do not count as one")]
    public void Other_changes_keep_the_rule()
    {
        Assert.Equal("\"c\" integer CHECK (\"c\" > 10) NOT NULL", Edit("\"c\" integer CHECK (\"c\" > 10)", new AlterColumn("t", "c", Nullable: false)));
        Assert.Equal(
            "\"c\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"c\", 14, 2))",
            Edit(
                "\"c\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"c\", 12, 2))",
                new AlterColumn("t", "c", new TypeRef(ColumnType.Decimal, 12, 2), new TypeRef(ColumnType.Decimal, 14, 2))));
    }
}
