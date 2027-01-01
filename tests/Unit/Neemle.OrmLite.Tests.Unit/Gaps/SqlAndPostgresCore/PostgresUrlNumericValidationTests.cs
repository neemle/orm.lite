using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class PostgresUrlNumericValidationTests
{
    [Theory]
    [Trait("Provenance", "ORML-341 FULL R2 SUP-02")]
    [InlineData("max_pool_size", 1)]
    [InlineData("min_pool_size", 0)]
    [InlineData("command_timeout", 0)]
    public void A_number_terminated_by_a_decoded_nul_is_refused(
        string key,
        int floor)
    {
        var options = new OrmLiteOptions
        {
            Url = $"postgres://h/db?{key}=9%00",
        };

        var refusal = Assert.Throws<InvalidOperationException>(
            () => PostgresProviderFactory.ConnectionStringOf(options));

        Assert.Equal(
            $"OrmLite:Url query option '{key}' is not a whole number "
            + $"of at least {floor}.",
            refusal.Message);
    }
}
