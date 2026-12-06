using System.Globalization;
using Neemle.OrmLite.Sqlite;
using static Neemle.OrmLite.Tests.DecimalRows;

namespace Neemle.OrmLite.Tests.Unit.Decimals;

// ORML-527 on the Unit tier: the exact sum and the exact average of decimal texts that the SQLite aggregates
// orm_decimal_sum and orm_decimal_average fold (SqliteDecimalTotal), whatever the range of the sum. Three oracles
// (section 0.17), none of them the code under test: hand-stated constants with their identity written beside them,
// DecimalOracle (BigInteger over the stripped digits, the answer built by inserting a point into a string,
// tests/Common) and, in the range where System.Decimal is exact, System.Decimal arithmetic. The rows are the same rows
// of the Integration tier, which runs them through the registered functions of a real SQLite engine.
public sealed class SqliteDecimalTotalTests
{
    private static SqliteDecimalTotal.Sum Fold(params string?[] values) =>
        values.Aggregate(default(SqliteDecimalTotal.Sum), SqliteDecimalTotal.Add);

    public static TheoryData<string?[], string?> SumRows()
    {
        var rows = new TheoryData<string?[], string?>();
        foreach (var (values, expected) in Sums) rows.Add(values, expected);
        return rows;
    }

    [Theory(DisplayName = "the sum of decimal texts is exact whatever its size, and keeps the largest scale written")]
    [MemberData(nameof(SumRows))]
    public void A_sum_is_exact(string?[] values, string? expected)
    {
        Assert.Equal(expected, SqliteDecimalTotal.Text(Fold(values)));
        Assert.Equal(expected, DecimalOracle.Sum(values));
    }

    [Fact(DisplayName = "the narrow lane ends exactly past 2^96 - 1, and where a scale does not line up in 128 bits")]
    public void The_lane_changes_exactly_where_the_decimal_range_ends()
    {
        var atMax = Fold([.. Repeat(Nines, 7), "9228162514264337593543950342"]);
        var negativeAtMax = Fold([.. Repeat("-" + Nines, 7), "-9228162514264337593543950342"]);

        Assert.False(atMax.IsWide);
        Assert.False(negativeAtMax.IsWide);
        Assert.True(SqliteDecimalTotal.Add(atMax, "1").IsWide);
        Assert.True(SqliteDecimalTotal.Add(negativeAtMax, "-1").IsWide);
        Assert.False(Fold("1.5", "1.25").IsWide);
        Assert.True(Fold(DecimalMax, "0.0000000000000000000000000001").IsWide);
        Assert.True(Fold("0.0000000000000000000000000001", DecimalMax).IsWide);
        Assert.True(SqliteDecimalTotal.Add(Fold(Repeat(Nines, 8)), "-1").IsWide);
    }

    [Fact(DisplayName = "a total is a value: adding to it never changes it, so two groups from one seed never meet")]
    public void A_total_is_immutable()
    {
        var one = SqliteDecimalTotal.Add(default, "1");
        var three = SqliteDecimalTotal.Add(one, "2");
        var six = SqliteDecimalTotal.Add(one, "5");
        var wideA = SqliteDecimalTotal.Add(Fold(Repeat(Nines, 8)), "8");
        var wideB = SqliteDecimalTotal.Add(Fold(Repeat(Nines, 8)), "9");

        Assert.Equal("1|3|6", string.Join("|", new[] { one, three, six }.Select(SqliteDecimalTotal.Text)));
        Assert.Equal("80000000000000000000000000000", SqliteDecimalTotal.Text(wideA));
        Assert.Equal("80000000000000000000000000001", SqliteDecimalTotal.Text(wideB));
        Assert.Null(SqliteDecimalTotal.Text(default));
    }

    [Fact(DisplayName = "the sum and the average write their sign and digits with the invariant culture")]
    public void The_text_ignores_the_current_culture()
    {
        var odd = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        odd.NumberFormat.NegativeSign = "~";
        odd.NumberFormat.NumberDecimalSeparator = ",";
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = odd;
            Assert.Equal("-3", SqliteDecimalTotal.Text(Fold("-5", "2")));
            Assert.Equal("-2.75", SqliteDecimalTotal.Text(Fold("-1.5", "-1.25")));
            var wide = Fold([.. Repeat("-" + Nines, 8), "-8"]);
            Assert.Equal("-80000000000000000000000000000", SqliteDecimalTotal.Text(wide));
            Assert.Equal("-2", SqliteDecimalTotal.Average(Fold("-1", "-2"), 0));
            Assert.Equal("-0.13", SqliteDecimalTotal.Average(Fold("-0.125"), 2));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact(DisplayName = "a text decimal.Parse refuses is refused as before: only the sum is unbounded, never an input")]
    public void An_input_that_is_no_decimal_is_refused()
    {
        Assert.Throws<OverflowException>(() => Fold("79228162514264337593543950336"));
        Assert.Throws<OverflowException>(() => Fold("123456789012345678901234567890"));
        Assert.Throws<OverflowException>(() => Fold("1", "-79228162514264337593543950336"));
        Assert.Throws<FormatException>(() => Fold("abc"));
        Assert.Throws<FormatException>(() => Fold("1", "1e3"));
        Assert.Throws<FormatException>(() => Fold(string.Empty));
    }

    public static TheoryData<string?[], long, string?> AverageRows()
    {
        var rows = new TheoryData<string?[], long, string?>();
        foreach (var (values, places, expected) in Averages) rows.Add(values, places, expected);
        return rows;
    }

    [Theory(DisplayName = "the average is the mean rounded once to the stated scale, half away from zero")]
    [MemberData(nameof(AverageRows))]
    public void An_average_is_rounded_once(string?[] values, long places, string? expected)
    {
        Assert.Equal(expected, SqliteDecimalTotal.Average(Fold(values), places));
        if (places is >= 0 and <= 28) Assert.Equal(expected, DecimalOracle.Average(values, (int)places));
    }

    [Theory(DisplayName = "a scale outside 0 to 28 is refused as before, even one that an int cast would turn into 2")]
    [InlineData(-1L)]
    [InlineData(29L)]
    [InlineData(4294967298L)]
    [InlineData(long.MinValue)]
    public void A_scale_outside_the_range_is_refused(long places)
    {
        var total = Fold("1.234");

        var refusal = Assert.Throws<ArgumentOutOfRangeException>(() => SqliteDecimalTotal.Average(total, places));

        Assert.Contains("28", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a seeded differential: 1 to 28 digits, scales 0 to 28, 1 to 200 rows, equal to the oracle")]
    public void A_seeded_differential_agrees_with_the_oracle()
    {
        var random = new Random(527);
        for (var round = 0; round < 300; round++)
        {
            var values = Enumerable.Range(0, random.Next(1, 201))
                .Select(_ => random.Next(8) == 0 ? null : DecimalRows.RandomText(random))
                .ToArray();
            var places = random.Next(0, 29);

            Assert.True(
                DecimalOracle.Sum(values) == SqliteDecimalTotal.Text(Fold(values)),
                $"round {round}: {string.Join(",", values)}");
            Assert.True(
                DecimalOracle.Average(values, places) == SqliteDecimalTotal.Average(Fold(values), places),
                $"round {round} at {places}: {string.Join(",", values)}");
        }
    }

    [Fact(DisplayName = "inside the range System.Decimal is exact, and its sum is the text the exact sum writes")]
    public void In_range_sums_equal_decimal_arithmetic()
    {
        var random = new Random(5272);
        for (var round = 0; round < 200; round++)
        {
            var values = Enumerable.Range(0, random.Next(1, 40))
                .Select(_ => random.Next(-1_000_000_000, 1_000_000_000) / (decimal)Math.Pow(10, random.Next(0, 9)))
                .ToList();
            var texts = values.Select(v => v.ToString(CultureInfo.InvariantCulture)).ToArray();

            var written = SqliteDecimalTotal.Text(Fold(texts))!;

            Assert.Equal(values.Sum().ToString(CultureInfo.InvariantCulture), written);
        }
    }
}
