using System.Data.Common;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.PoolOptions;

// ORML-275 AC3 and AC4 for provider 'sqlite', on the provider and the data source the factory builds (the data source is
// created without opening the file).
public sealed class SqlitePoolOptionsDataSourceTests
{
    private static OrmLiteOptions Options(Action<OrmLiteOptions>? set = null, string? connectionString = null)
    {
        var options = new OrmLiteOptions { Provider = "sqlite", Path = connectionString is null ? "pool-unit.db" : null, ConnectionString = connectionString };
        set?.Invoke(options);
        return options;
    }

    private static DbDataSource Source(OrmLiteOptions options) =>
        SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);

    [Fact(DisplayName = "CommandTimeoutSeconds becomes the Default Timeout of the data source and the busy wait of the provider")]
    public async Task The_command_timeout_is_applied()
    {
        var options = Options(o => o.CommandTimeoutSeconds = 7);
        await using var source = Source(options);

        Assert.Equal("7", ConnectionStrings.Read(source, "Default Timeout"));
        Assert.Equal(TimeSpan.FromSeconds(7), ((SqliteProvider)SqliteProviderFactory.Instance.CreateProvider(options)).BusyTimeout);
    }

    [Fact(DisplayName = "with no typed pool option the data source keeps the default timeout of thirty seconds")]
    public async Task Without_typed_options_nothing_changes()
    {
        var options = Options();
        await using var source = Source(options);

        Assert.Equal("30", ConnectionStrings.Read(source, "Default Timeout"));
        Assert.Equal(TimeSpan.FromSeconds(30), ((SqliteProvider)SqliteProviderFactory.Instance.CreateProvider(options)).BusyTimeout);
    }

    [Fact(DisplayName = "settings bound from key and value pairs reach the sqlite data source as well")]
    public async Task Bound_settings_are_applied()
    {
        var options = ConnectionStrings.Bound(("Provider", "sqlite"), ("Path", "bound.db"), ("CommandTimeoutSeconds", "11"));
        await using var source = Source(options);

        Assert.Equal("11", ConnectionStrings.Read(source, "Default Timeout"));
    }

    [Theory(DisplayName = "an option that has no meaning on SQLite is refused by name, as Host is")]
    [InlineData("MaxPoolSize", "5")]
    [InlineData("MinPoolSize", "1")]
    [InlineData("ApplicationName", "billing-api")]
    public void A_pool_option_is_refused(string option, string value)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Source(Options(o => ConnectionStrings.Set(o, option, value))));

        Assert.Equal($"OrmLite:{option} does not apply to provider 'sqlite'; remove it.", refused.Message);
    }

    [Theory(DisplayName = "a command timeout below one second is refused naming the option, in the provider and in the data source")]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_timeout_below_one_is_refused(int seconds)
    {
        var options = Options(o => o.CommandTimeoutSeconds = seconds);

        var data = Assert.Throws<InvalidOperationException>(() => Source(options));
        var provider = Assert.Throws<InvalidOperationException>(() => SqliteProviderFactory.Instance.CreateProvider(options));

        foreach (var refused in new[] { data, provider })
        {
            Assert.Contains("OrmLite:CommandTimeoutSeconds", refused.Message, StringComparison.Ordinal);
            Assert.Contains(seconds.ToString(System.Globalization.CultureInfo.InvariantCulture), refused.Message, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "CommandTimeoutSeconds together with BusyTimeoutSeconds is refused naming both, as SQLite has one such wait")]
    public void Both_timeouts_are_refused()
    {
        var options = Options(o => { o.CommandTimeoutSeconds = 5; o.BusyTimeoutSeconds = 6; });

        var refused = Assert.Throws<InvalidOperationException>(() => Source(options));

        Assert.Contains("OrmLite:CommandTimeoutSeconds", refused.Message, StringComparison.Ordinal);
        Assert.Contains("OrmLite:BusyTimeoutSeconds", refused.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "CommandTimeoutSeconds beside a connection string that carries a timeout is refused naming the option")]
    [InlineData("Data Source=x.db;Default Timeout=9")]
    [InlineData("Data Source=x.db;Command Timeout=9")]
    public void A_timeout_in_the_connection_string_is_refused(string connectionString)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Source(Options(o => o.CommandTimeoutSeconds = 5, connectionString)));

        Assert.Contains("OrmLite:CommandTimeoutSeconds", refused.Message, StringComparison.Ordinal);
        Assert.Contains("ConnectionString", refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "CommandTimeoutSeconds beside a connection string without a timeout is applied")]
    public async Task The_timeout_applies_to_a_connection_string_without_one()
    {
        await using var source = Source(Options(o => o.CommandTimeoutSeconds = 5, "Data Source=x.db"));

        Assert.Equal("5", ConnectionStrings.Read(source, "Default Timeout"));
    }
}
