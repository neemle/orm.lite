// Provenance (ORML-367, FULL, round 2): reviewer-authored, placed unchanged except this header.
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.SqlText;

// ORML-367 (round 2, F6-R2-5): the window is cut in UTF-16 units, so a whole surrogate pair (legal text) at its edge
// is shown as one orphan half, <U+D83D>, beside the real defect - a code point the name never held alone.
public sealed class SqlWriterMessageWindowPairTests
{
    [Fact(DisplayName = "the refusal window never cuts a whole surrogate pair in half")]
    public void The_window_keeps_a_surrogate_pair_whole()
    {
        var name = "a\0" + new string('a', 29) + "\U0001F600";

        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Ident(name));

        Assert.Contains("U+0000 at index 1", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("<U+D83D>", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("<U+DE00>", error.Message, StringComparison.Ordinal);
        Assert.Contains("\U0001F600", error.Message, StringComparison.Ordinal);
    }
}
