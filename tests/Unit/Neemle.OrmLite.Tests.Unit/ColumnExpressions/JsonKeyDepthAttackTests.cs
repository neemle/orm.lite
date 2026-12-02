// Provenance (section 803.8): ORML-280, FULL, round 2. Reviewer-authored source, placed unchanged except for this header line.
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

public sealed class JsonKeyDepthAttackTests
{
    [Fact(DisplayName = "ATTACK-4 a key read of a shallow member succeeds when an unrelated member nests 1100 deep", Skip = "HELD (section 803.8): ORML-523 owes a key read that survives an unrelated deep member (ORML-280 FULL round 2, finding R3-08, attempt A4)")]
    public void Shallow_key_read_is_not_refused_by_an_unrelated_deep_member()
    {
        var deep = new string('[', 1100) + new string(']', 1100);
        var document = "{\"k\":\"v\",\"deep\":" + deep + "}";

        Assert.Equal("v", (string?)SqliteJsonFunctions.ExtractText(document, "k"));
    }
}
