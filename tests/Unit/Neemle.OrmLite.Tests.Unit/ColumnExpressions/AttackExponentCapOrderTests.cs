// Provenance (section 803.8): ORML-280, FULL, round 1. Reviewer-authored source, placed unchanged except for the header line and the namespace line.
using System;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ATTACK S1: a number written with an exponent beyond the collation cap must still be ordered by value.
public sealed class AttackExponentCapOrderTests
{
    [Theory(DisplayName = "ATTACK S1 a number written with an exponent beyond 10000 is ordered by value")]
    [InlineData("1e10001", "2", 1)]
    [InlineData("1e10001", "1e9999", 1)]
    [InlineData("1e20000", "5", 1)]
    [InlineData("1e-10001", "0.5", -1)]
    public void Exponent_beyond_the_cap_is_ordered_by_value(string left, string right, int expected) =>
        Assert.Equal(expected, Math.Sign(SqliteDecimal.Compare(left, right)));
}
