using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Behaviour;

public sealed class PostgresServerVersionRenderingTests
{
    [Theory(DisplayName = "a server older than PostgreSQL 16 is refused with the version it reported, the minimum "
        + "and the feature that needs it")]
    [InlineData(150004, "15.4")]
    [InlineData(140000, "14.0")]
    [InlineData(90624, "9.6.24")]
    public void An_older_server_is_refused_by_name(int number, string shown)
    {
        var refusal = Assert.Throws<NotSupportedException>(() => PostgresServerVersion.Require(number));

        var older = "PostgreSQL " + shown + " is older than the minimum 16";
        Assert.Contains(older, refusal.Message, StringComparison.Ordinal);
        Assert.Contains("pg_input_is_valid", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("provider 'postgres'", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "PostgreSQL 16 and every later version pass")]
    [InlineData(160000)]
    [InlineData(160013)]
    [InlineData(170002)]
    [InlineData(180000)]
    public void A_server_from_16_on_passes(int number)
    {
        PostgresServerVersion.Require(number);
    }
}
