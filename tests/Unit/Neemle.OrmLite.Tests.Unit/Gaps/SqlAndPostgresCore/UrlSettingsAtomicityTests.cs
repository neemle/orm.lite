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

    [Theory]
    [Trait("Provenance", "ORML-341 FULL R2 MUT-02")]
    [InlineData("?a=1&a=2")]
    [InlineData("?a=1&b")]
    [InlineData("?a=1&b=")]
    [InlineData("?a=1&bad%20key=2")]
    [InlineData("?a=1&=2")]
    public void Every_structural_defect_precedes_the_first_pair(string query)
    {
        using var pairs = UrlSettings.Pairs(query, "OrmLite:Url")
            .GetEnumerator();

        Assert.Throws<InvalidOperationException>(() =>
        {
            pairs.MoveNext();
        });
    }
}
