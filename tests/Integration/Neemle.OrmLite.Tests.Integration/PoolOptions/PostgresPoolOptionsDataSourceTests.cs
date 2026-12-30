using System.Data.Common;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Integration.PoolOptions;

// ORML-275 AC2 and AC4 for provider 'postgres', on the data source the factory builds (nothing connects: a data source
// is created without opening a connection, and a refusal is thrown before one exists).
public sealed class PostgresPoolOptionsDataSourceTests
{
    private static OrmLiteOptions Options(string? connectionString = null, Action<OrmLiteOptions>? set = null)
    {
        var options = new OrmLiteOptions { Provider = "postgres", Host = "127.0.0.1", Database = "pool_unit", ConnectionString = connectionString };
        if (connectionString is not null) options.Host = null;
        set?.Invoke(options);
        return options;
    }

    private static DbDataSource Source(OrmLiteOptions options, DbLaneKind lane = DbLaneKind.Request) =>
        PostgresProviderFactory.Instance.CreateDataSource(options, lane);

    [Fact(DisplayName = "the four typed options reach the data source the postgres factory creates")]
    public async Task The_typed_options_are_applied()
    {
        await using var source = Source(Options(set: o =>
        {
            o.MaxPoolSize = 5;
            o.MinPoolSize = 2;
            o.ApplicationName = "billing-api";
            o.CommandTimeoutSeconds = 45;
        }));

        Assert.Equal("5", ConnectionStrings.Read(source, "Maximum Pool Size"));
        Assert.Equal("2", ConnectionStrings.Read(source, "Minimum Pool Size"));
        Assert.Equal("billing-api", ConnectionStrings.Read(source, "Application Name"));
        Assert.Equal("45", ConnectionStrings.Read(source, "Command Timeout"));
    }

    [Fact(DisplayName = "settings bound from key and value pairs reach the data source as well")]
    public async Task Bound_settings_are_applied()
    {
        var options = ConnectionStrings.Bound(("Provider", "postgres"), ("Host", "127.0.0.1"), ("MaxPoolSize", "9"), ("ApplicationName", "bound"));
        await using var source = Source(options);

        Assert.Equal("9", ConnectionStrings.Read(source, "Maximum Pool Size"));
        Assert.Equal("bound", ConnectionStrings.Read(source, "Application Name"));
    }

    [Fact(DisplayName = "with no typed pool option the connection string carries none of the four keywords (nothing changes for existing settings)")]
    public async Task Without_typed_options_nothing_is_added()
    {
        await using var source = Source(Options());

        Assert.False(ConnectionStrings.Carries(source, "Maximum Pool Size"));
        Assert.False(ConnectionStrings.Carries(source, "Minimum Pool Size"));
        Assert.False(ConnectionStrings.Carries(source, "Application Name"));
        Assert.False(ConnectionStrings.Carries(source, "Command Timeout"));
    }

    [Fact(DisplayName = "every lane of a context gets its own data source, so its own pool, with the same typed settings")]
    public async Task Every_lane_has_its_own_pool_of_the_same_size()
    {
        var options = Options(set: o => o.MaxPoolSize = 4);
        await using var request = Source(options, DbLaneKind.Request);
        await using var background = Source(options, DbLaneKind.Background);
        await using var ops = Source(options, DbLaneKind.Ops);

        Assert.NotSame(request, background);
        Assert.NotSame(background, ops);
        foreach (var source in new[] { request, background, ops })
            Assert.Equal("4", ConnectionStrings.Read(source, "Maximum Pool Size"));
    }

    [Fact(DisplayName = "two option sets with different sizes give two data sources of those sizes")]
    public async Task Two_option_sets_have_independent_sizes()
    {
        await using var small = Source(Options(set: o => o.MaxPoolSize = 2));
        await using var large = Source(Options(set: o => o.MaxPoolSize = 20));

        Assert.NotSame(small, large);
        Assert.Equal("2", ConnectionStrings.Read(small, "Maximum Pool Size"));
        Assert.Equal("20", ConnectionStrings.Read(large, "Maximum Pool Size"));
    }

    [Fact(DisplayName = "a typed option and a connection string that carries another of the keywords merge")]
    public async Task A_typed_option_merges_with_other_keywords_of_the_connection_string()
    {
        await using var source = Source(Options("Host=127.0.0.1;Database=pool_unit;Maximum Pool Size=7", o => o.MinPoolSize = 2));

        Assert.Equal("7", ConnectionStrings.Read(source, "Maximum Pool Size"));
        Assert.Equal("2", ConnectionStrings.Read(source, "Minimum Pool Size"));
    }

    [Fact(DisplayName = "the edges of the valid ranges are accepted: a zero command timeout, a zero minimum, a minimum equal to the maximum")]
    public async Task The_edges_are_valid()
    {
        await using var source = Source(Options(set: o =>
        {
            o.CommandTimeoutSeconds = 0;
            o.MinPoolSize = 0;
            o.MaxPoolSize = 1;
        }));
        await using var equal = Source(Options(set: o => { o.MinPoolSize = 3; o.MaxPoolSize = 3; }));

        Assert.Equal("0", ConnectionStrings.Read(source, "Command Timeout"));
        Assert.Equal("0", ConnectionStrings.Read(source, "Minimum Pool Size"));
        Assert.Equal("1", ConnectionStrings.Read(source, "Maximum Pool Size"));
        Assert.Equal("3", ConnectionStrings.Read(equal, "Minimum Pool Size"));
    }

    [Theory(DisplayName = "a typed option whose keyword the connection string already carries is refused naming the option, whichever spelling the keyword has")]
    [InlineData("MaxPoolSize", "5", "Maximum Pool Size=7")]
    [InlineData("MaxPoolSize", "5", "MaxPoolSize=7")]
    [InlineData("MinPoolSize", "1", "Minimum Pool Size=2")]
    [InlineData("MinPoolSize", "1", "MinPoolSize=2")]
    [InlineData("ApplicationName", "typed", "Application Name=in-string")]
    [InlineData("ApplicationName", "typed", "ApplicationName=in-string")]
    [InlineData("CommandTimeoutSeconds", "9", "Command Timeout=30")]
    [InlineData("CommandTimeoutSeconds", "9", "CommandTimeout=30")]
    public void A_double_setting_is_refused(string option, string value, string keyword)
    {
        var options = Options("Host=127.0.0.1;Database=pool_unit;" + keyword, o => ConnectionStrings.Set(o, option, value));

        var refused = Assert.Throws<InvalidOperationException>(() => Source(options));

        Assert.Contains("OrmLite:" + option, refused.Message, StringComparison.Ordinal);
        Assert.Contains("ConnectionString", refused.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "an invalid typed value is refused naming the option before any data source exists")]
    [InlineData("MaxPoolSize", "0")]
    [InlineData("MaxPoolSize", "-4")]
    [InlineData("MinPoolSize", "-1")]
    [InlineData("CommandTimeoutSeconds", "-1")]
    [InlineData("ApplicationName", "")]
    [InlineData("ApplicationName", "   ")]
    public void An_invalid_value_is_refused(string option, string value)
    {
        var options = Options(set: o => ConnectionStrings.Set(o, option, value));

        var refused = Assert.Throws<InvalidOperationException>(() => Source(options));

        Assert.Contains("OrmLite:" + option, refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a minimum above the maximum is refused naming MinPoolSize, typed together or against a maximum of the connection string")]
    public void A_minimum_above_the_maximum_is_refused()
    {
        var both = Assert.Throws<InvalidOperationException>(() => Source(Options(set: o => { o.MinPoolSize = 6; o.MaxPoolSize = 5; })));
        var typedMin = Assert.Throws<InvalidOperationException>(() =>
            Source(Options("Host=127.0.0.1;Maximum Pool Size=5", o => o.MinPoolSize = 6)));
        var typedMax = Assert.Throws<InvalidOperationException>(() =>
            Source(Options("Host=127.0.0.1;Minimum Pool Size=6", o => o.MaxPoolSize = 5)));

        foreach (var refused in new[] { both, typedMin, typedMax })
        {
            Assert.Contains("MinPoolSize", refused.Message, StringComparison.Ordinal);
            Assert.Contains("MaxPoolSize", refused.Message, StringComparison.Ordinal);
        }
    }

    [Theory(DisplayName = "pool sizes are refused naming the option when pooling is off, set by the Pooling option or by the connection string")]
    [InlineData("MaxPoolSize")]
    [InlineData("MinPoolSize")]
    public void A_pool_size_without_a_pool_is_refused(string option)
    {
        var viaOption = Assert.Throws<InvalidOperationException>(() =>
            Source(Options(set: o => { o.Pooling = false; ConnectionStrings.Set(o, option, "1"); })));
        var viaString = Assert.Throws<InvalidOperationException>(() =>
            Source(Options("Host=127.0.0.1;Pooling=false", o => ConnectionStrings.Set(o, option, "1"))));

        foreach (var refused in new[] { viaOption, viaString })
        {
            Assert.Contains("OrmLite:" + option, refused.Message, StringComparison.Ordinal);
            Assert.Contains("Pooling", refused.Message, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "the application name and the command timeout do not need a pool, so pooling off accepts them")]
    public async Task Pooling_off_accepts_the_session_settings()
    {
        await using var source = Source(Options(set: o => { o.Pooling = false; o.ApplicationName = "solo"; o.CommandTimeoutSeconds = 5; }));

        Assert.Equal("solo", ConnectionStrings.Read(source, "Application Name"));
        Assert.Equal("5", ConnectionStrings.Read(source, "Command Timeout"));
    }

    [Fact(DisplayName = "the refusal shows no password")]
    public void A_refusal_does_not_echo_the_password()
    {
        var password = Guid.NewGuid().ToString("N");
        var options = Options(set: o => { o.Password = password; o.MaxPoolSize = 0; });

        var refused = Assert.Throws<InvalidOperationException>(() => Source(options));

        Assert.DoesNotContain(password, refused.Message, StringComparison.Ordinal);
    }
}
