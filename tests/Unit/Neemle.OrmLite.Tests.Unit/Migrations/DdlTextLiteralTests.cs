using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-279 on the Unit tier: the text-literal check of the DDL literal path (DdlLiterals), reached through the public
// InsertData and DeleteData members. A string or a char holding a NUL or half of a surrogate pair is refused by name
// with nothing recorded; a valid pair, an emoji and an empty string are written as a text literal.
public sealed class DdlTextLiteralTests
{
    private static readonly ISqlProvider[] Providers = [SqliteProvider.Instance, PostgresProvider.Instance];

    private static MigrationBuilder Busy(ISqlProvider provider) => new MigrationBuilder(provider).DropTable("earlier");

    // A lone surrogate cannot travel through an xUnit data attribute: the runner serialises the argument and writes the
    // same U+FFFD for every lone surrogate, so two such cases collide and one is silently dropped. Each case is named
    // and its value is built here.
    private static object Value(string name) => name switch
    {
        "nul in a string" => "a\0b",
        "only a nul" => "\0",
        "nul char" => '\0',
        "high in a string" => "a\uD83Db",
        "high at the end" => "end\uD83D",
        "only a high" => "\uD83D",
        "low in a string" => "a\uDE00b",
        "only a low" => "\uDE00",
        "low then high" => "\uDE00\uD83D",
        "pair after a high" => "\uD83D\U0001F600",
        "high char" => '\uD83D',
        "low char" => '\uDE00',
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory(DisplayName = "a string or char with a NUL, a lone high surrogate or a lone low surrogate is refused by InsertData and DeleteData, naming the defect, and nothing is recorded")]
    [InlineData("nul in a string")]
    [InlineData("only a nul")]
    [InlineData("nul char")]
    [InlineData("high in a string")]
    [InlineData("high at the end")]
    [InlineData("only a high")]
    [InlineData("low in a string")]
    [InlineData("only a low")]
    [InlineData("low then high")]
    [InlineData("pair after a high")]
    [InlineData("high char")]
    [InlineData("low char")]
    public void A_defective_value_is_refused(string name)
    {
        var value = Value(name);
        var nul = name.StartsWith("nul", StringComparison.Ordinal) || name == "only a nul";
        foreach (var provider in Providers)
        {
            var insert = Busy(provider);
            var inserted = Assert.Throws<ArgumentException>(() => insert.InsertData("t", ["c"], [value]));
            var delete = Busy(provider);
            var deleted = Assert.Throws<ArgumentException>(() => delete.DeleteData("t", "c", value));

            foreach (var error in new[] { inserted, deleted })
            {
                Assert.Equal("value", error.ParamName);
                Assert.Contains(nul ? "U+0000" : "lone surrogate", error.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(nul ? "lone surrogate" : "U+0000", error.Message, StringComparison.Ordinal);
            }

            Assert.Single(insert.Nodes);
            Assert.Single(delete.Nodes);
        }
    }

    [Theory(DisplayName = "a valid surrogate pair, an emoji, text around a pair, an empty string and a char are written as a text literal")]
    [InlineData("\U0001F600", "'\U0001F600'")]
    [InlineData("a\U0001F600", "'a\U0001F600'")]
    [InlineData("\U0001F600\U0001F601", "'\U0001F600\U0001F601'")]
    [InlineData("", "''")]
    [InlineData("plain", "'plain'")]
    public void A_valid_value_is_written(string text, string literal)
    {
        foreach (var provider in Providers)
        {
            var builder = Busy(provider).InsertData("t", ["c"], [text]);

            Assert.Contains("VALUES (" + literal + ")", builder.Render(provider)[1], StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "a char that is not a surrogate is written as a one-character text literal")]
    public void A_plain_char_is_written()
    {
        foreach (var provider in Providers)
        {
            var builder = Busy(provider).InsertData("t", ["c"], ['x']);

            Assert.Contains("VALUES ('x')", builder.Render(provider)[1], StringComparison.Ordinal);
        }
    }
}
