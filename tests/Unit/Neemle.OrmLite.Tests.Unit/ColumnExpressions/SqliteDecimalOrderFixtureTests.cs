using Xunit;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

[Trait("Provenance", "ORML-513 FULL round 1")]
public sealed class SqliteDecimalOrderFixtureTests
{
    [Fact]
    public void Long_decimal_rows_can_distinguish_numeric_order_from_ordinal_order()
    {
        Assert.Contains(SqliteNumericReaderGapTests.LongAgainstShort(), row =>
            Math.Sign(string.CompareOrdinal((string)row[0]!, (string)row[1]!))
                != (int)row[2]!);
    }
}
