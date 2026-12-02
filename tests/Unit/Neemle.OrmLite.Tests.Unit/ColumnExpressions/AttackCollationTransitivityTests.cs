// Provenance (section 803.8): ORML-280, FULL, round 1. Reviewer-authored source, placed unchanged except for the header line and the namespace line.
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ATTACK S2: a collation must order any three texts transitively, or a sort or a search over it is undefined.
public sealed class AttackCollationTransitivityTests
{
    [Fact(DisplayName = "ATTACK S2 the decimal collation is transitive over a number beyond the exponent cap, a plain number and a two-digit number")]
    public void Collation_is_transitive_over_mixed_texts()
    {
        const string a = "1e10001";
        const string b = "2";
        const string c = "10";
        Assert.True(SqliteDecimal.Compare(a, b) < 0);
        Assert.True(SqliteDecimal.Compare(b, c) < 0);
        Assert.True(SqliteDecimal.Compare(a, c) < 0, "transitivity: a < b and b < c require a < c");
    }
}
