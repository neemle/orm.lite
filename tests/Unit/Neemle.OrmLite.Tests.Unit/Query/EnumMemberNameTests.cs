using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Query;

public sealed class EnumMemberNameTests
{
    [Fact]
    public void The_write_side_and_the_read_side_agree_on_exactly_which_strings_are_members()
    {
        foreach (var accepted in new[] { "low", "LOW", "Low", " high ", "high" })
            Assert.True(OrmEnum.TryParseExact<FixturePriority>(accepted, out _), accepted);

        foreach (var refused in new[] { "", "  ", "URGENT", "7", "1", "low,high", "lo" })
            Assert.False(OrmEnum.TryParseExact<FixturePriority>(refused, out _), refused);
    }
}
