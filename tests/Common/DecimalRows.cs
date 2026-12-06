namespace Neemle.OrmLite.Tests;

// ORML-527: the rows of the exact decimal sum and average that every tier states for itself. The Unit tier folds them
// through SqliteDecimalTotal, the Integration tier through the registered SQLite functions and, beside PostgreSQL's own
// SUM and round(avg(x), t), in the Postgres-named class. The expected texts are hand-stated (the identity of each
// big constant is written beside it) and DecimalOracle states them again from the input texts.
internal static class DecimalRows
{
    internal const string Nines = "9999999999999999999999999999";

    internal const string DecimalMax = "79228162514264337593543950335";

    internal static readonly (string?[] Values, string? Expected)[] Sums =
    [
        // the ticket row: eight times 10^28 - 1 is 8 * 10^28 - 8
        (Repeat(Nines, 8), "79999999999999999999999999992"),
        // eight times 10^26 - 0.01 is 8 * 10^26 - 0.08
        (Repeat("99999999999999999999999999.99", 8), "799999999999999999999999999.92"),
        // seven times Nines is 69999999999999999999999999993; plus 9228162514264337593543950342 is decimal.MaxValue
        ([.. Repeat(Nines, 7), "9228162514264337593543950342"], DecimalMax),
        ([.. Repeat(Nines, 7), "9228162514264337593543950342", "1"], "79228162514264337593543950336"),
        (Repeat("-" + Nines, 8), "-79999999999999999999999999992"),
        // lining 10^-28 up to a total of decimal.MaxValue does not fit 128 bits: in both orders
        ([DecimalMax, "0.0000000000000000000000000001"], DecimalMax + ".0000000000000000000000000001"),
        (["0.0000000000000000000000000001", DecimalMax], DecimalMax + ".0000000000000000000000000001"),
        (["0.9999999999999999999999999999", "1"], "1.9999999999999999999999999999"),
        (["1", "0.9999999999999999999999999999"], "1.9999999999999999999999999999"),
        // mixed scales in both orders, the largest scale is kept
        (["1.5", "1.25"], "2.75"),
        (["1.25", "1.5"], "2.75"),
        (["1.10", "2.20"], "3.30"),
        (["3", "0.50", "0.125"], "3.625"),
        // signs, cancellation (the scale stays, a zero has no sign), a text with a plus and one without a leading digit
        (["-5", "2"], "-3"),
        (["-1.5", "-1.25"], "-2.75"),
        (["1.5", "-1.5"], "0.0"),
        (["5", "-5"], "0"),
        (["-0.5", "0.25"], "-0.25"),
        (["+3", ".5"], "3.5"),
        // a null is no row
        ([null, "1.5", null, "2"], "3.5"),
        ([null, null], null),
        ([], null),
    ];

    // The stated scale is a long: the aggregate reads its second argument as one.
    internal static readonly (string?[] Values, long Places, string? Expected)[] Averages =
    [
        // the top of the range: 8 * (10^28 - 1) / 8
        (Repeat(Nines, 8), 0, Nines),
        // half away from zero, both signs, rounded once
        (["1", "2"], 0, "2"),
        (["-1", "-2"], 0, "-2"),
        (["0.125"], 2, "0.13"),
        (["-0.125"], 2, "-0.13"),
        (["0.124"], 2, "0.12"),
        (["-0.001"], 2, "0.00"),
        // a null is no row, and is not counted
        ([null, "1", "2", null], 0, "2"),
        ([null, "1", "2", null], 1, "1.5"),
        (["1", null, "2", null, "6"], 1, "3"),
        // the text rule: the scale of the sum when the stated one is wider, the stated one when it is not
        (["10.5", "20.5"], 4, "15.5"),
        (["2.00", "2.00", "3.00"], 4, "2.3333"),
        (["2.500"], 2, "2.50"),
        (["0.0", "0.0", "0.0"], 2, "0.0"),
        (["1.5", "2.5"], 1, "2.0"),
        (["1.50", "2.50"], 5, "2.00"),
        (["1.25", "1.5"], 3, "1.375"),
        (["7"], 3, "7"),
        // the extremes of the stated scale, and a prime count
        (["1", "0", "0"], 28, "0.3333333333333333333333333333"),
        (["2", "0", "0"], 28, "0.6666666666666666666666666667"),
        (["5"], 28, "5"),
        (["5"], 0, "5"),
        // 26 integer digits and four places is 30 digits, more than System.Decimal holds: the old quotient was cut at
        // 28
        (["99999999999999999999999999", "99999999999999999999999999", "99999999999999999999999998"], 4,
            "99999999999999999999999998.6667"),
        // no value at all is null, and the stated scale is not looked at
        ([], 29, null),
        ([null, null], -1, null),
    ];

    internal static string?[] Repeat(string? value, int count) => [.. Enumerable.Repeat(value, count)];

    // 1 to 28 digits with a point `scale` digits from the end (0 to all of them), a sign half of the time.
    internal static string RandomText(Random random)
    {
        var count = random.Next(1, 29);
        var scale = random.Next(0, count + 1);
        var digits = new string([.. Enumerable.Range(0, count).Select(_ => (char)('0' + random.Next(10)))]);
        var whole = count > scale ? digits[..(count - scale)] : "0";
        var text = scale == 0 ? digits : whole + "." + digits[(count - scale)..];
        return (random.Next(2) == 0 ? "-" : string.Empty) + text;
    }
}
