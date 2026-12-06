using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.SqlText;

// ORML-367 (FULL round 2, F6-R2-5): the start edge of the refusal window, the twin of the end edge a reviewer test
// holds. The window starts 30 units before the defect; on the low half of a whole pair it takes the pair.
public sealed class SqlWriterWindowStartPairTests
{
    [Fact(DisplayName = "the refusal window that would start on the low half of a pair starts on the pair")]
    public void The_window_start_keeps_a_surrogate_pair_whole()
    {
        var name = "\U0001F600" + new string('a', 29) + "\0";

        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Ident(name));

        Assert.Contains("U+0000 at index 31", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("<U+DE00>", error.Message, StringComparison.Ordinal);
        var near = "near \"\U0001F600" + new string('a', 29) + "<U+0000>\"";
        Assert.Contains(near, error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a window end that is a lone half is not widened")]
    public void A_lone_half_at_the_edge_is_shown_as_a_code_point()
    {
        var name = "a\0" + new string('a', 29) + (char)0xD83D + "b";

        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Ident(name));

        var near = "near \"a<U+0000>" + new string('a', 29) + "<U+D83D>\"";
        Assert.Contains(near, error.Message, StringComparison.Ordinal);
    }
}
