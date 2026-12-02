// Provenance (section 803.8): ORML-280, FULL, round 1. Reviewer-authored source S2, adapted by the DEV lane of ORML-522 (see the note below).
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ATTACK S2: a collation must order any three texts transitively, or a sort or a search over it is undefined.
//
// Adaptation (recorded in the DEV RECORD of ORML-522): the held source asserted Compare("1e10001", "2") < 0, which is the ordinal
// fallback the defect produced and contradicts S1, which asserts the same pair is 1 (a number of exponent 10001 is above 2).
// Both cannot hold. The intent of S2 is transitivity over a number beyond the old cap, a plain number and a two-digit number;
// it is kept, with the order the value gives (1e10001 above 10 above 2), and checked over every ordering of the three texts.
public sealed class AttackCollationTransitivityTests
{
    [Fact(DisplayName = "ATTACK S2 the decimal collation is transitive over a number beyond the exponent cap, a plain number and a two-digit number")]
    public void Collation_is_transitive_over_mixed_texts()
    {
        const string a = "1e10001";
        const string b = "2";
        const string c = "10";
        Assert.True(SqliteDecimal.Compare(b, c) < 0);
        Assert.True(SqliteDecimal.Compare(c, a) < 0);
        Assert.True(SqliteDecimal.Compare(b, a) < 0, "transitivity: 2 < 10 and 10 < 1e10001 require 2 < 1e10001");

        string[] texts = [a, b, c];
        foreach (var x in texts)
            foreach (var y in texts)
                foreach (var z in texts)
                    if (SqliteDecimal.Compare(x, y) < 0 && SqliteDecimal.Compare(y, z) < 0)
                        Assert.True(SqliteDecimal.Compare(x, z) < 0, $"{x} < {y} and {y} < {z} require {x} < {z}");
    }
}
