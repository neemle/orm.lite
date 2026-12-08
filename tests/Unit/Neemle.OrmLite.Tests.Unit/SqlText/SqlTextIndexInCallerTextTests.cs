using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.SqlText;

// ORML-375 (TL finding F1): the index a refusal reports is the index in the CALLER'S text. PostgreSQL writes a text
// with a backslash as an escape string with the backslash doubled; the check must see the text before that doubling,
// or "a\<NUL>b" is reported at index 3 while the caller's text holds the NUL at index 2. The expected indices are typed
// by hand from the text. A lone surrogate cannot sit in an attribute argument, so a case carries its code unit as a
// number and the test builds the text.
public sealed class SqlTextIndexInCallerTextTests
{
    private static readonly ISqlProvider[] Providers = [PostgresProvider.Instance, SqliteProvider.Instance];

    [Theory(DisplayName = "a refused string literal reports the index in the caller's text, backslashes before it included")]
    [InlineData("a\\", 0, 2)]
    [InlineData("\\\\", 0xD800, 2)]
    [InlineData("\\", 0xD800, 1)]
    [InlineData("a\\b\\c", 0xDC00, 5)]
    [InlineData("\\'\\", 0xDFFF, 3)]
    [InlineData("", 0, 0)]
    public void A_literal_reports_the_index_of_the_callers_text(string head, int unit, int index)
    {
        var text = head + (char)unit + "b";
        foreach (var provider in Providers)
        {
            var error = Assert.Throws<ArgumentException>(
                () => provider.CreateSerializer().Fragment(new StringLit(text)));

            Assert.Equal("value", error.ParamName);
            Assert.Contains($"U+{unit:X4} at index {index})", error.Message, StringComparison.Ordinal);
        }
    }

    [Theory(DisplayName = "a refused Like / ILike escape and a refused name report their own index")]
    [InlineData(0)]
    [InlineData(0xD800)]
    [InlineData(0xDC00)]
    public void An_escape_character_is_index_zero_and_a_name_keeps_its_backslashes(int unit)
    {
        foreach (var provider in Providers)
        {
            var escape = Assert.Throws<ArgumentException>(() => provider.CreateSerializer()
                .Fragment(new Like(new StringLit("a"), new StringLit("b"), (char)unit)));
            Assert.Equal("value", escape.ParamName);
            Assert.Contains($"U+{unit:X4} at index 0)", escape.Message, StringComparison.Ordinal);

            var name = Assert.Throws<ArgumentException>(
                () => provider.CreateSerializer().Fragment(new TableRef("a\\b" + (char)unit)));
            Assert.Equal("identifier", name.ParamName);
            Assert.Contains($"U+{unit:X4} at index 3", name.Message, StringComparison.Ordinal);
        }
    }
}
