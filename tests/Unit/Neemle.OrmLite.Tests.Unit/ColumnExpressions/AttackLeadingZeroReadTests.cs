// Provenance (section 803.8): ORML-280, FULL, round 1. Reviewer-authored source, placed unchanged except for the header line and the namespace line.
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ATTACK S3: leading zeros are not significant digits, so a member that spells one with many of them reads as its number.
public sealed class AttackLeadingZeroReadTests
{
    [Fact(DisplayName = "ATTACK S3 leading zeros do not count against the whole-digit cap")]
    public void Leading_zeros_are_not_whole_digits()
    {
        var member = new string('0', 200_000) + "1";
        var text = SqliteJsonInput.NumericText(member);
        Assert.NotNull(text);
        Assert.Equal(0, SqliteDecimal.Compare(text!, "1"));
    }
}
