using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-279 on the Unit tier: what the filtered CreateIndex and CreateUniqueIndex overloads refuse at the call when a
// condition's text cannot be a SQL text literal (a NUL, half of a surrogate pair), and what they still accept. Each
// refusal is pinned by its parameter name, the index's name, the 1-based condition position and the defect it names,
// and by the builder recording nothing for it. The same refusal runs through the migration runner on both engines in
// the Integration tier (PartialIndexScenario).
public sealed class PartialIndexFilterTextTests
{
    private const string Nul = "a NUL character (U+0000)";
    private const string Lone = "a lone surrogate";

    // unique x terms: the four overloads that carry a filter.
    public static TheoryData<bool, bool> Overloads => new()
    {
        { false, false },
        { false, true },
        { true, false },
        { true, true },
    };

    private static MigrationBuilder Add(MigrationBuilder builder, bool unique, bool terms, params IndexCondition[] filter)
    {
        if (terms)
        {
            IndexTerm[] key = [IndexTerm.Asc("email")];
            return unique ? builder.CreateUniqueIndex("ix_text", "members", key, filter) : builder.CreateIndex("ix_text", "members", key, filter);
        }

        string[] columns = ["email"];
        return unique ? builder.CreateUniqueIndex("ix_text", "members", columns, filter) : builder.CreateIndex("ix_text", "members", columns, filter);
    }

    private static ArgumentException Refused(bool unique, bool terms, params IndexCondition[] filter)
    {
        var builder = new MigrationBuilder(SqliteProvider.Instance).DropIndex("earlier");
        var earlier = Assert.Single(builder.Nodes);

        var error = Assert.Throws<ArgumentException>(() => Add(builder, unique, terms, filter));

        Assert.Same(earlier, Assert.Single(builder.Nodes));
        return error;
    }

    [Theory(DisplayName = "text with a NUL in the first condition is refused by the filter parameter, naming the index, condition 1 and the NUL")]
    [MemberData(nameof(Overloads))]
    public void Nul_in_the_first_condition(bool unique, bool terms)
    {
        var error = Refused(unique, terms, IndexCondition.Of("status", IndexFilterOp.Equal, "a\0b"), IndexCondition.NotNull("ready"));

        Assert.Equal("filter", error.ParamName);
        Assert.Contains("Condition 1 ", error.Message, StringComparison.Ordinal);
        Assert.Contains("'ix_text'", error.Message, StringComparison.Ordinal);
        Assert.Contains(Nul, error.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "text with a NUL in a later condition is refused naming that condition's 1-based position")]
    [MemberData(nameof(Overloads))]
    public void Nul_in_a_later_condition(bool unique, bool terms)
    {
        var error = Refused(
            unique, terms,
            IndexCondition.NotNull("ready"),
            IndexCondition.Of("rank", IndexFilterOp.Greater, 3L),
            IndexCondition.Of("status", IndexFilterOp.NotEqual, "x\0"));

        Assert.Equal("filter", error.ParamName);
        Assert.Contains("Condition 3 ", error.Message, StringComparison.Ordinal);
        Assert.Contains("'ix_text'", error.Message, StringComparison.Ordinal);
        Assert.Contains(Nul, error.Message, StringComparison.Ordinal);
    }

    // A lone surrogate cannot travel through an xUnit data attribute (the runner serialises the argument and writes
    // U+FFFD for it), so each case is named and the text is built here.
    private static string LoneText(string name) => name switch
    {
        "high" => "\uD83D",
        "low" => "\uDE00",
        "low then high" => "a\uDE00\uD83Db",
        "pair after a high" => "a\uD83D\U0001F600",
        "high at the end" => "end\uD83D",
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory(DisplayName = "text holding half of a surrogate pair is refused by the filter parameter, naming the index, the position and the lone surrogate")]
    [InlineData("high")]
    [InlineData("low")]
    [InlineData("low then high")]
    [InlineData("pair after a high")]
    [InlineData("high at the end")]
    public void Lone_surrogate_text(string name)
    {
        var error = Refused(false, false, IndexCondition.NotNull("ready"), IndexCondition.Of("status", IndexFilterOp.Equal, LoneText(name)));

        Assert.Equal("filter", error.ParamName);
        Assert.Contains("Condition 2 ", error.Message, StringComparison.Ordinal);
        Assert.Contains("'ix_text'", error.Message, StringComparison.Ordinal);
        Assert.Contains(Lone, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Nul, error.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a NUL is named as a NUL and a lone surrogate as a lone surrogate, not the other way round")]
    [InlineData("a\0b", Nul, Lone)]
    [InlineData("high", Lone, Nul)]
    public void The_defect_is_the_one_in_the_text(string name, string named, string notNamed)
    {
        var text = name == "high" ? LoneText(name) : name;
        var error = Refused(true, true, IndexCondition.Of("status", IndexFilterOp.Less, text));

        Assert.Contains(named, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(notNamed, error.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "IsNull and NotNull ignore their value, so a NUL or a lone surrogate there is accepted and rendered as the null test")]
    [InlineData(IndexFilterOp.IsNull, "a\0b", "\"c\" IS NULL")]
    [InlineData(IndexFilterOp.IsNull, "high", "\"c\" IS NULL")]
    [InlineData(IndexFilterOp.NotNull, "a\0b", "\"c\" IS NOT NULL")]
    [InlineData(IndexFilterOp.NotNull, "low", "\"c\" IS NOT NULL")]
    public void Null_tests_ignore_their_value(IndexFilterOp op, string ignored, string rendered)
    {
        var provider = SqliteProvider.Instance;
        var value = ignored is "high" or "low" ? LoneText(ignored) : ignored;
        var builder = new MigrationBuilder(provider).CreateIndex("ix_text", "members", ["email"], new IndexCondition("c", op, value));

        Assert.EndsWith("WHERE " + rendered, Assert.Single(builder.Render(provider)), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "text a SQL literal can carry (a quote, a surrogate pair, an emoji, an empty string, other control characters) is accepted and written as a typed literal")]
    [InlineData("it's", "'it''s'")]
    [InlineData("", "''")]
    [InlineData("\U0001F600", "'\U0001F600'")]
    [InlineData("a\U0001F600", "'a\U0001F600'")]
    [InlineData("\U0001F600z", "'\U0001F600z'")]
    [InlineData("tab\there\u0001", "'tab\there\u0001'")]
    public void Valid_text_is_accepted(string text, string literal)
    {
        foreach (ISqlProvider provider in new ISqlProvider[] { SqliteProvider.Instance, PostgresProvider.Instance })
        {
            var builder = new MigrationBuilder(provider).CreateUniqueIndex(
                "ix_text", "members", ["email"], IndexCondition.Of("status", IndexFilterOp.Equal, text));

            Assert.EndsWith("WHERE \"status\" = " + literal, Assert.Single(builder.Render(provider)), StringComparison.Ordinal);
        }
    }

    [Theory(DisplayName = "an empty filter is refused by the filter parameter and names the index")]
    [MemberData(nameof(Overloads))]
    public void An_empty_filter_names_the_index(bool unique, bool terms)
    {
        var error = Refused(unique, terms);

        Assert.Equal("filter", error.ParamName);
        Assert.Contains("'ix_text'", error.Message, StringComparison.Ordinal);
        Assert.Contains("at least one condition", error.Message, StringComparison.Ordinal);
    }
}
