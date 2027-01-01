using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class PostgresUrlNormalizationTests
{
    [Fact]
    public void A_normalized_path_cannot_hide_a_misplaced_credential()
    {
        var user = FreshCredential.New();
        var secret = FreshCredential.New();
        var url = $"postgres://{user}:12/{secret}@db.example/../app";

        var refusal = Assert.Throws<InvalidOperationException>(() =>
            PostgresProviderFactory.ConnectionStringOf(
                new OrmLiteOptions { Url = url }));

        Assert.DoesNotContain(user, refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, refusal.Message, StringComparison.Ordinal);
    }
}
