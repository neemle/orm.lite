// Provenance (ORML-367, FULL, round 1): reviewer-authored, placed unchanged except this header.
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.SqlText;

// ORML-367 shows the defect and its place. The window escapes C0 and surrogates only, so a C1 control, DEL or
// a bidi/line-separator format character reaches the message raw: a log line the caller did not write.
public sealed class SqlWriterMessageCharacterTests
{
    // A lone surrogate cannot stand in an attribute, so every case carries its code unit as a number.
    public static TheoryData<int> ShownRaw() => new() { 0x007F, 0x0085, 0x2028, 0x2029, 0x202E, 0xFEFF };

    [Theory(DisplayName = "a control or format character beside the defect is shown as a code point, not as itself")]
    [MemberData(nameof(ShownRaw))]
    public void The_window_escapes_every_control_and_format_character(int unit)
    {
        var name = "a" + (char)unit + "\0b";

        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Ident(name));

        Assert.Contains($"<U+{unit:X4}>", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(((char)unit).ToString(), error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a plain space in the window is still shown as a space")]
    public void A_space_is_shown_as_a_space()
    {
        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Ident("a b\0c"));

        Assert.Contains("near \"a b<U+0000>c\"", error.Message, StringComparison.Ordinal);
    }
}
