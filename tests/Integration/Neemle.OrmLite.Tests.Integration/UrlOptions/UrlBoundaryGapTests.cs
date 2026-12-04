using System.Data.Common;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Integration.PoolOptions;

namespace Neemle.OrmLite.Tests.Integration.UrlOptions;

// QA regression gap (ORML-293): query options whose empty value would otherwise be accepted, the edges of the valid
// ranges, and the pool-size rules not reaching a plain ConnectionString. Mutants V21, V30, V31 and V35 survived the
// existing tests.
public sealed class UrlBoundaryGapTests
{
    private static DbDataSource Source(OrmLiteOptions options) =>
        PostgresProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);

    private static OrmLiteOptions Url(string url) => new() { Provider = "postgres", Url = url };

    [Theory(DisplayName = "a query option with no value is refused naming the key, also where an empty value would be accepted by its keyword")]
    [InlineData("application_name")]
    [InlineData("schema")]
    [InlineData("max_pool_size")]
    [InlineData("command_timeout")]
    public void An_empty_value_is_refused(string key)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Source(Url($"postgres://db.example/app?{key}=")));

        Assert.Contains("OrmLite:Url", refused.Message, StringComparison.Ordinal);
        Assert.Contains($"'{key}'", refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the edges of the valid ranges are accepted: command_timeout=0 (no limit) and min_pool_size=0")]
    public async Task The_range_edges_are_valid()
    {
        await using var source = Source(Url("postgres://db.example/app?command_timeout=0&min_pool_size=0&max_pool_size=1"));

        Assert.Equal("0", ConnectionStrings.Read(source, "Command Timeout"));
        Assert.Equal("0", ConnectionStrings.Read(source, "Minimum Pool Size"));
        Assert.Equal("1", ConnectionStrings.Read(source, "Maximum Pool Size"));
    }

    [Fact(DisplayName = "the pooling-off rule for pool sizes reaches what the URL or an option set, not a plain ConnectionString")]
    public async Task A_plain_connection_string_is_left_to_the_driver()
    {
        var plain = new OrmLiteOptions { Provider = "postgres", ConnectionString = "Host=127.0.0.1;Pooling=false;Maximum Pool Size=5" };

        await using var source = Source(plain);

        Assert.Equal("5", ConnectionStrings.Read(source, "Maximum Pool Size"));
        Assert.Equal("False", ConnectionStrings.Read(source, "Pooling"));
    }
}
