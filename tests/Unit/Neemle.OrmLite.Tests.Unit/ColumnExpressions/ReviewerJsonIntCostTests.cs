// Provenance (section 803.8): ORML-280, FULL, round 2 (reviewer proposal, placed unchanged except for this header).
using System.Diagnostics;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// Reviewer round 2, attempt R2-2 (SPEED). orm_json_int reads a JSON member through SqliteJsonInput.Int32, which builds the whole
// BigInteger (ParseInteger -> DecimalMagnitude / NonDecimalMagnitude, SqliteJsonInput.cs:100-113, 167-224) before it compares the
// value with the int range. Neither path is gated by TooManyDigits (called only from NonDecimal). A 300,000-digit member therefore
// costs quadratic time on each row that holds it, and the value is out of range, so the call must refuse it at once.
// The time budget is a reviewer estimate, not a measurement: the lane must check it on CI hardware before it is kept.
public sealed class ReviewerJsonIntCostTests
{
    private const long BudgetMilliseconds = 1000;

    [Fact(Skip = "HELD (section 803.8): ORML-523 owes the fix; routing record comment de94c0b4-a118-45a4-8499-5ad611f495ac on ORML-523 (ORML-280 FULL pass on head 3b99bf3b, round 2, finding R4-04)")]
    public void A_long_decimal_digit_string_is_refused_quickly()
    {
        var text = new string('9', 300_000);
        var watch = Stopwatch.StartNew();
        Assert.Throws<OverflowException>(() => SqliteJsonInput.Int32(text));
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < BudgetMilliseconds, $"refused after {watch.ElapsedMilliseconds} ms");
    }

    [Fact(Skip = "HELD (section 803.8): ORML-523 owes the fix; routing record comment de94c0b4-a118-45a4-8499-5ad611f495ac on ORML-523 (ORML-280 FULL pass on head 3b99bf3b, round 2, finding R4-04)")]
    public void A_long_hexadecimal_digit_string_is_refused_quickly()
    {
        var text = "0x" + new string('f', 300_000);
        var watch = Stopwatch.StartNew();
        Assert.Throws<OverflowException>(() => SqliteJsonInput.Int32(text));
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < BudgetMilliseconds, $"refused after {watch.ElapsedMilliseconds} ms");
    }
}
