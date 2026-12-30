using System.Data.Common;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Integration.PoolOptions;

namespace Neemle.OrmLite.Tests.Integration.UrlOptions;

// ORML-293 for provider 'postgres' on the data source the factory builds from OrmLite:Url (nothing connects).
public sealed class PostgresUrlDataSourceTests
{
    private const string Account = "{user}:{password}%2F{tail}";

    private static OrmLiteOptions Options(string url, Action<OrmLiteOptions>? set = null)
    {
        var options = new OrmLiteOptions { Provider = "postgres", Url = url };
        set?.Invoke(options);
        return options;
    }

    private static DbDataSource Source(OrmLiteOptions options) =>
        PostgresProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);

    private static DbDataSource Source(string url) => Source(Options(url));

    [Fact(DisplayName = "every part and every mapped query option of a postgres URL reaches the data source")]
    public async Task The_whole_url_is_mapped()
    {
        await using var source = Source(GeneratedCredentials.Fill("postgres://{user}%40user:{password}%2F{tail}@db.example:6543/my%20db"
            + "?sslmode=verify-full&schema=tenant_a&application_name=billing&max_pool_size=8&min_pool_size=2&command_timeout=45"));

        Assert.Equal("db.example", ConnectionStrings.Read(source, "Host"));
        Assert.Equal("6543", ConnectionStrings.Read(source, "Port"));
        Assert.Equal(GeneratedCredentials.User + "@user", ConnectionStrings.Read(source, "Username"));
        Assert.Equal("my db", ConnectionStrings.Read(source, "Database"));
        Assert.Equal("VerifyFull", ConnectionStrings.Read(source, "SSL Mode"));
        Assert.Equal("tenant_a", ConnectionStrings.Read(source, "Search Path"));
        Assert.Equal("billing", ConnectionStrings.Read(source, "Application Name"));
        Assert.Equal("8", ConnectionStrings.Read(source, "Maximum Pool Size"));
        Assert.Equal("2", ConnectionStrings.Read(source, "Minimum Pool Size"));
        Assert.Equal("45", ConnectionStrings.Read(source, "Command Timeout"));
        Assert.DoesNotContain(GeneratedCredentials.Password, source.ConnectionString, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the schemes postgres and postgresql both read a URL, and a host alone is enough")]
    [InlineData("postgres://db.example/app", "db.example", "app")]
    [InlineData("postgresql://db.example/app", "db.example", "app")]
    [InlineData("postgres://[::1]:5433/app", "::1", "app")]
    [InlineData("postgres://db.example", "db.example", null)]
    public async Task The_schemes_and_the_minimal_forms(string url, string host, string? database)
    {
        await using var source = Source(url);

        Assert.Equal(host, ConnectionStrings.Read(source, "Host"));
        Assert.Equal(database, ConnectionStrings.Read(source, "Database"));
    }

    [Theory(DisplayName = "each sslmode of the URL maps onto the driver's SSL Mode")]
    [InlineData("disable", "Disable")]
    [InlineData("allow", "Allow")]
    [InlineData("prefer", "Prefer")]
    [InlineData("require", "Require")]
    [InlineData("verify-ca", "VerifyCA")]
    [InlineData("verify-full", "VerifyFull")]
    public async Task Every_sslmode_maps(string mode, string driver)
    {
        await using var source = Source("postgres://db.example/app?sslmode=" + mode);

        Assert.Equal(driver, ConnectionStrings.Read(source, "SSL Mode"));
    }

    [Fact(DisplayName = "a user without a password and a password that is empty are both read")]
    public async Task Credentials_may_be_partial()
    {
        await using var onlyUser = Source(GeneratedCredentials.Fill("postgres://{user}@db.example/app"));
        await using var emptyPassword = Source(GeneratedCredentials.Fill("postgres://{user}:@db.example/app"));

        Assert.Equal(GeneratedCredentials.User, ConnectionStrings.Read(onlyUser, "Username"));
        Assert.Equal(GeneratedCredentials.User, ConnectionStrings.Read(emptyPassword, "Username"));
    }

    [Fact(DisplayName = "a percent-encoded user with no password is decoded as well")]
    public async Task A_user_alone_is_decoded()
    {
        await using var source = Source(GeneratedCredentials.Fill("postgres://{user}%40user@db.example/app"));

        Assert.Equal(GeneratedCredentials.User + "@user", ConnectionStrings.Read(source, "Username"));
    }

    [Fact(DisplayName = "a blank Url is no Url, so the discrete options still decide")]
    public void A_blank_url_is_unset()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Source(Options("  ")));

        Assert.Contains("OrmLite:Host", refused.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a URL that cannot be read, or has a query option that is not mapped or not valid, is refused naming OrmLite:Url and never echoes the password")]
    [InlineData("mysql://" + Account + "@db.example/app", null)]
    [InlineData("not a url {password}%2F{tail}", null)]
    [InlineData("postgres://" + Account + "@db.example/app#frag", null)]
    [InlineData("postgres://" + Account + "@db.example:notaport/app", null)]
    [InlineData("postgres://" + Account + "@db.example/a/b", null)]
    [InlineData("postgres://" + Account + "@db.example/app?foo=1", "foo")]
    [InlineData("postgres://" + Account + "@db.example/app?pooling=false", "pooling")]
    [InlineData("postgres://" + Account + "@db.example/app?=1", null)]
    [InlineData("postgres://" + Account + "@db.example/app?sslmode", "sslmode")]
    [InlineData("postgres://" + Account + "@db.example/app?sslmode=", "sslmode")]
    [InlineData("postgres://" + Account + "@db.example/app?sslmode=require&sslmode=prefer", "sslmode")]
    [InlineData("postgres://" + Account + "@db.example/app?sslmode=sometimes", "sslmode")]
    [InlineData("postgres://" + Account + "@db.example/app?max_pool_size=0", "max_pool_size")]
    [InlineData("postgres://" + Account + "@db.example/app?max_pool_size=many", "max_pool_size")]
    [InlineData("postgres://" + Account + "@db.example/app?min_pool_size=-1", "min_pool_size")]
    [InlineData("postgres://" + Account + "@db.example/app?command_timeout=-1", "command_timeout")]
    [InlineData("postgres://" + Account + "@db.example/app?command_timeout=soon", "command_timeout")]
    public void A_bad_url_is_refused(string url, string? key)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Source(GeneratedCredentials.Fill(url)));

        Assert.Contains("OrmLite:Url", refused.Message, StringComparison.Ordinal);
        if (key is not null) Assert.Contains($"'{key}'", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(GeneratedCredentials.Password, refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("db.example", refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the refusal of an unmapped query option lists the mapped ones")]
    public void An_unmapped_option_lists_the_mapped_ones()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Source("postgres://db.example/app?foo=1"));

        foreach (var name in new[] { "sslmode", "schema", "application_name", "max_pool_size", "min_pool_size", "command_timeout" })
            Assert.Contains(name, refused.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a Url beside another way to say where the database is, is refused naming both options")]
    [InlineData("ConnectionString")]
    [InlineData("Host")]
    [InlineData("Port")]
    [InlineData("Database")]
    [InlineData("Username")]
    [InlineData("Password")]
    public void A_url_and_another_connection_setting_are_refused(string other)
    {
        var options = Options(GeneratedCredentials.Fill("postgres://" + Account + "@db.example/app"), o =>
        {
            switch (other)
            {
                case "ConnectionString": o.ConnectionString = "Host=other"; break;
                case "Host": o.Host = "other"; break;
                case "Port": o.Port = 5432; break;
                case "Database": o.Database = "other"; break;
                case "Username": o.Username = Guid.NewGuid().ToString("N"); break;
                default: o.Password = Guid.NewGuid().ToString("N"); break;
            }
        });

        var refused = Assert.Throws<InvalidOperationException>(() => Source(options));

        Assert.Contains("OrmLite:Url", refused.Message, StringComparison.Ordinal);
        Assert.Contains("OrmLite:" + other, refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(GeneratedCredentials.Password, refused.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a typed pool or session option beside the same setting in the URL is refused naming the typed option")]
    [InlineData("application_name=x", "ApplicationName", "typed")]
    [InlineData("max_pool_size=5", "MaxPoolSize", "7")]
    [InlineData("min_pool_size=1", "MinPoolSize", "2")]
    [InlineData("command_timeout=9", "CommandTimeoutSeconds", "20")]
    public void A_typed_option_and_the_url_conflict(string query, string option, string value)
    {
        var options = Options("postgres://db.example/app?" + query, o => ConnectionStrings.Set(o, option, value));

        var refused = Assert.Throws<InvalidOperationException>(() => Source(options));

        Assert.Contains("OrmLite:" + option, refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a typed option the URL does not carry merges with it, and the merged pool sizes are checked")]
    public async Task Typed_options_merge_with_the_url()
    {
        await using var merged = Source(Options("postgres://db.example/app?max_pool_size=5", o => o.MinPoolSize = 2));
        var order = Assert.Throws<InvalidOperationException>(() =>
            Source(Options("postgres://db.example/app?max_pool_size=3", o => o.MinPoolSize = 4)));
        var both = Assert.Throws<InvalidOperationException>(() =>
            Source("postgres://db.example/app?max_pool_size=3&min_pool_size=4"));
        var unpooled = Assert.Throws<InvalidOperationException>(() =>
            Source(Options("postgres://db.example/app?max_pool_size=3", o => o.Pooling = false)));

        Assert.Equal("5", ConnectionStrings.Read(merged, "Maximum Pool Size"));
        Assert.Equal("2", ConnectionStrings.Read(merged, "Minimum Pool Size"));
        Assert.Contains("MinPoolSize", order.Message, StringComparison.Ordinal);
        Assert.Contains("MinPoolSize", both.Message, StringComparison.Ordinal);
        Assert.Contains("Pooling", unpooled.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "settings bound from key and value pairs read the URL as well")]
    public async Task A_bound_url_is_read()
    {
        var options = ConnectionStrings.Bound(("Provider", "postgres"), ("Url", "postgres://bound.example/app?application_name=bound"));
        await using var source = Source(options);

        Assert.Equal("bound.example", ConnectionStrings.Read(source, "Host"));
        Assert.Equal("bound", ConnectionStrings.Read(source, "Application Name"));
    }
}
