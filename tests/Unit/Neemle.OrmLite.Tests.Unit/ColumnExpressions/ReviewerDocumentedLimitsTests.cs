// Provenance (section 803.8): ORML-280, FULL, round 2 (reviewer proposal, placed unchanged except for this header).
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// Reviewer round 2, attempt R3 (DOCS). Each Fact checks one sentence of docs/migrations.md (564-578) or CHANGELOG.md (49-52).
public sealed class ReviewerDocumentedLimitsTests
{
    private static string Zeros(int n) => new string('0', n);

    [Fact]
    public void A_whole_part_of_131072_digits_is_read_and_one_more_is_not()
    {
        Assert.NotNull(SqliteJsonInput.NumericText("1" + Zeros(131071)));
        Assert.Null(SqliteJsonInput.NumericText("1" + Zeros(131072)));
        Assert.NotNull(SqliteJsonInput.NumericText("1e131071"));
        Assert.Null(SqliteJsonInput.NumericText("1e131072"));
    }

    [Fact]
    public void A_fraction_of_16383_digits_is_read_and_one_more_is_not()
    {
        // 16383 digits after the point is in; the zeros after the point count toward it (see the text finding on CHANGELOG 51).
        Assert.NotNull(SqliteJsonInput.NumericText("0." + Zeros(16382) + "1"));
        Assert.Null(SqliteJsonInput.NumericText("0." + Zeros(16383) + "1"));
        Assert.NotNull(SqliteJsonInput.NumericText("1e-16383"));
        Assert.Null(SqliteJsonInput.NumericText("1e-16384"));
        Assert.NotNull(SqliteJsonInput.NumericText("1000e-3"));
    }

    [Fact]
    public void An_exponent_beyond_1073741823_is_not_read_and_a_zero_is_held_to_the_scale_and_exponent_only()
    {
        Assert.Null(SqliteJsonInput.NumericText("1e1073741824"));
        Assert.Null(SqliteJsonInput.NumericText("1e99999999999"));
        Assert.NotNull(SqliteJsonInput.NumericText("0e1073741823"));
    }

    [Fact]
    public void Hexadecimal_spellings_are_held_to_the_same_131072_digits()
    {
        Assert.NotNull(SqliteJsonInput.NumericText("0x" + new string('f', 108_000)));
        Assert.Null(SqliteJsonInput.NumericText("0x" + new string('f', 109_000)));
    }

    [Fact]
    public void NaN_and_the_infinities_read_as_missing()
    {
        Assert.Null(SqliteJsonInput.NumericText("NaN"));
        Assert.Null(SqliteJsonInput.NumericText("Infinity"));
        Assert.Null(SqliteJsonInput.NumericText("-inf"));
    }

    [Fact(Skip = "HELD (section 803.8): ORML-528 owes the docs wording or the cap; routing record is the item ORML-528 itself, whose summary names finding R4-05 and this test (ORML-280 FULL pass on head 3b99bf3b, round 2)")]
    public void The_collation_orders_an_exponent_beyond_10_to_the_17_by_value_as_the_docs_say()
    {
        // Expected to FAIL today: Exponent() clamps at 10^17 (SqliteDecimal.cs:72, 128), so the two texts compare equal.
        Assert.True(SqliteDecimal.Compare("1e100000000000000001", "1e100000000000000000") > 0);
        Assert.True(SqliteDecimal.Compare("1e-100000000000000000", "1e-100000000000000001") > 0);
    }
}
