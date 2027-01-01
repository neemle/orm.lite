using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class UrlSettingsAtomicityTests
{
    [Fact]
    [Trait("Provenance", "ORML-341 FULL R1 MUT-05")]
    public void A_defective_query_exposes_no_valid_prefix()
    {
        using var pairs = UrlSettings
            .Pairs("?a=1&", "OrmLite:Url")
            .GetEnumerator();

        var refusal = Assert.Throws<InvalidOperationException>(() =>
        {
            pairs.MoveNext();
        });

        Assert.Equal(
            "OrmLite:Url has an empty query option.",
            refusal.Message);
    }
}
