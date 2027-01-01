using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class UrlRefusalRedactionTests
{
    [Fact]
    public void A_malformed_value_tail_is_not_repeated_in_a_refusal()
    {
        var secret = FreshCredential.New();
        var options = new OrmLiteOptions
        {
            Url = $"postgres://h/db?application_name=prefix&{secret}",
        };

        var refusal = Assert.Throws<InvalidOperationException>(() =>
            PostgresProviderFactory.ConnectionStringOf(options));

        Assert.DoesNotContain(
            secret, refusal.Message, StringComparison.Ordinal);
    }
}
