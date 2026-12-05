// Provenance (ORML-367, FULL, round 1): reviewer-authored, placed unchanged except this header.
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.SqlText;

// The refusal window is copied into logs. A character that is invisible, ends a line, or reverses the
// direction of the text must be shown as a code point, exactly as a control below U+0020 already is.
public sealed class SqlWriterMessageEscapingTests
{
    [Theory(DisplayName = "the refusal window shows every invisible or line-changing character as a code point")]
    [InlineData(0x7F)]
    [InlineData(0x85)]
    [InlineData(0x9F)]
    [InlineData(0x200B)]
    [InlineData(0x2028)]
    [InlineData(0x2029)]
    [InlineData(0x202E)]
    [InlineData(0xFEFF)]
    public void An_invisible_character_is_shown_as_a_code_point(int unit)
    {
        var name = "a" + (char)unit + "b" + (char)0xD800;

        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Ident(name));

        Assert.DoesNotContain(((char)unit).ToString(), error.Message, StringComparison.Ordinal);
        Assert.Contains($"<U+{unit:X4}>", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a refused string literal is not repeated in the message, as NameRules.Text promises")]
    public void A_literal_value_is_not_repeated()
    {
        var error = Assert.Throws<ArgumentException>(
            () => new SqlWriter().Str("sk-live-42\0rest-of-the-secret"));

        Assert.DoesNotContain("sk-live", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("rest-of-the-secret", error.Message, StringComparison.Ordinal);
        Assert.Contains("U+0000 at index 10", error.Message, StringComparison.Ordinal);
    }
}
