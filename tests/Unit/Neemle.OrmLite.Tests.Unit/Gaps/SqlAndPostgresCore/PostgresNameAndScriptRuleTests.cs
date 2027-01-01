using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class PostgresNameAndScriptRuleTests
{
    private static ConvertToLiveOnlyIndex Revert(params Node[] terms) =>
        new("gap_users", NodeList.Of(terms), "deleted_at", "ux_total", "ux_live", false, "1", true);

    private static string LoweredText(Node tree) =>
        PostgresProvider.Instance.CreateSerializer().Serialize(PostgresProvider.Instance.Lower(tree)).Text;

    [Theory(DisplayName = "an object kind is named in a refusal as the word a reader knows")]
    [InlineData("MATERIALIZED VIEW", "view")]
    [InlineData("TABLE", "table")]
    [InlineData(null, "object")]
    public void Object_kinds_are_named(string? kind, string name) =>
        Assert.Equal(name, PostgresNames.ObjectName(kind!));

    [Fact(DisplayName = "a qualified name is held part by part, and an absent name stays one absent part")]
    public void Name_parts_are_held()
    {
        var qualified = PostgresNames.Parts("table", "app.\"a.b\"").ToList();
        var absent = PostgresNames.Parts("table", null!).ToList();

        Assert.Equal([("table", "app"), ("table", "a.b")], qualified);
        var part = Assert.Single(absent);
        Assert.Equal("table", part.Kind);
        Assert.Null(part.Name);
    }

    [Fact(DisplayName = "the columns of a live-only key are the column of a plain term and of a lowered term")]
    public void Key_columns_are_read_from_their_terms()
    {
        var text = LoweredText(Revert(new ColumnRef("tenant"), new Call(Fn.Lower, [new ColumnRef("email")])));

        Assert.Contains("\"tenant\" IS NOT NULL", text, StringComparison.Ordinal);
        Assert.Contains("\"email\" IS NOT NULL", text, StringComparison.Ordinal);
        Assert.Contains("lower(email)", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a key term that is neither a column nor a lowered column is refused by its node's name")]
    public void A_foreign_key_term_is_refused()
    {
        var refusal = Assert.Throws<ArgumentException>(() => LoweredText(Revert(new IntLit(1))));

        Assert.StartsWith(
            "a key term is a column or a lowered column, not IntLit.", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a script drop of a constraint after a member of its table is refused, named or nameless")]
    [InlineData("fk_owner")]
    [InlineData(null)]
    public void A_drop_after_a_member_of_the_table_is_refused(string? constraint)
    {
        var script = new Script([new RenameTable("old", "t"), new DropForeignKey(constraint!, "t")]);

        var refusal = Assert.Throws<NotSupportedException>(() => PostgresScriptRules.Refuse(script));

        Assert.StartsWith(
            $"DropForeignKey of the constraint '{constraint}' of table 't' is a member of a Script after RenameTable,",
            refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the length of a constraint name is counted in bytes: 63 are kept and refused here, 64 are cut and are not")]
    [InlineData(31, "k", true)]
    [InlineData(32, "", false)]
    public void A_name_is_measured_in_bytes(int twoByteLetters, string tail, bool refused)
    {
        var name = new string('é', twoByteLetters) + tail;
        var script = new Script([new RenameTable("old", "t"), new DropForeignKey(name, "t")]);

        var refusal = Record.Exception(() => PostgresScriptRules.Refuse(script));

        Assert.Equal(refused ? typeof(NotSupportedException) : null, refusal?.GetType());
    }

    [Fact(DisplayName = "a drop of a constraint name the server would cut names no object it kept, and is not refused here")]
    public void A_drop_of_an_over_long_name_is_not_refused_by_the_script_rule()
    {
        var script = new Script([new RenameTable("old", "t"), new DropForeignKey(new string('k', 64), "t")]);

        Assert.Null(Record.Exception(() => PostgresScriptRules.Refuse(script)));
    }
}
