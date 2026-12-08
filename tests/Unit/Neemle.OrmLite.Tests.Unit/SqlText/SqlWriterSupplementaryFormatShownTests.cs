using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.SqlText;

// ORML-367 (section 803 delta): the refusal of a name shows a character that hides text or breaks a line as its code
// point, whether it is one UTF-16 unit or a whole surrogate pair (U+E0001, a tag character, is a supplementary format
// character that no terminal draws); a pair that is ordinary text (an emoji) is still shown as itself.
public sealed class SqlWriterSupplementaryFormatShownTests
{
    [Fact(DisplayName = "a whole supplementary format character in the window is shown as its code point")]
    public void A_supplementary_format_character_is_shown_as_its_code_point()
    {
        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Ident("a\U000E0001\0"));

        Assert.Contains("near \"a<U+E0001><U+0000>\"", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\U000E0001", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an ordinary supplementary character in the window is still shown as itself")]
    public void An_ordinary_supplementary_character_is_shown_as_itself()
    {
        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Ident("a\U0001F600\0"));

        Assert.Contains("near \"a\U0001F600<U+0000>\"", error.Message, StringComparison.Ordinal);
    }
}
