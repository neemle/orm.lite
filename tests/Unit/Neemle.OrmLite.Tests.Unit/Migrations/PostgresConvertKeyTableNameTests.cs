using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (803.8): ORML-418, FULL, round 1. The conversion block names the table in three places: the catalogue
// lookup (to_regclass), the LOCK TABLE and the replacing ALTER TABLE. A name must reach all three the same way, so a
// ConvertForeignKeyAction built directly (the record is public; ForeignKeyActionDdl.Up and Down validate the name, the
// node does not) with a percent sign, a quote or a dollar tag in a name converts the same key it finds.
public sealed class PostgresConvertKeyTableNameTests
{
    private static string Block(string table, string constraint = "fk") => new PostgresSerializer().Serialize(
        PostgresLowering.Lower(new ConvertForeignKeyAction(
            table, constraint, NodeList.Of([new ColumnRef("a")]), "parent", NodeList.Of([new ColumnRef("id")]),
            ReferentialAction.Cascade, ReferentialAction.NoAction, ReferentialAction.NoAction))).Text;

    [Fact(DisplayName = "a percent sign in the table name reaches the LOCK TABLE as it reaches the lookup")]
    public void A_percent_sign_is_not_doubled_in_the_lock()
    {
        var text = Block("a%b");

        Assert.Contains("to_regclass('\"a%b\"')", text, StringComparison.Ordinal);
        Assert.Contains("ALTER TABLE \"a%b\" DROP CONSTRAINT", text, StringComparison.Ordinal);
        Assert.Contains("LOCK TABLE \"a%b\" IN ACCESS EXCLUSIVE MODE;", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a quote in the table name is doubled in the lookup and in the lock")]
    public void A_quote_is_doubled_in_every_place()
    {
        var text = Block("a\"b");

        Assert.Contains("LOCK TABLE \"a\"\"b\" IN", text, StringComparison.Ordinal);
        Assert.Contains("to_regclass('\"a\"\"b\"')", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a dollar tag in a key name does not end the block")]
    public void A_dollar_tag_in_a_name_does_not_end_the_block()
    {
        var text = Block("child", "x$fk$y");

        var tag = text.Split(' ')[1];
        Assert.NotEqual("$fk$", tag);
        Assert.StartsWith("DO " + tag, text, StringComparison.Ordinal);
        Assert.EndsWith("END " + tag, text, StringComparison.Ordinal);
        Assert.Equal(2, text.Split(tag).Length - 1);
    }
}
