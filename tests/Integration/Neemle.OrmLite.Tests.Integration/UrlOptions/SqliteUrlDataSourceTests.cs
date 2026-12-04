using System.Data.Common;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Integration.PoolOptions;

namespace Neemle.OrmLite.Tests.Integration.UrlOptions;

// ORML-293 for provider 'sqlite' on the data source the factory builds from OrmLite:Url (the file is not opened).
public sealed class SqliteUrlDataSourceTests
{
    private static OrmLiteOptions Options(string url, Action<OrmLiteOptions>? set = null)
    {
        var options = new OrmLiteOptions { Provider = "sqlite", Url = url };
        set?.Invoke(options);
        return options;
    }

    private static DbDataSource Source(OrmLiteOptions options) =>
        SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);

    private static DbDataSource Source(string url) => Source(Options(url));

    [Theory(DisplayName = "the file of a sqlite URL is read from its relative, absolute, drive and percent-encoded forms")]
    [InlineData("sqlite:rel.db", "rel.db")]
    [InlineData("sqlite:///var/data/app.db", "/var/data/app.db")]
    [InlineData("sqlite:///C:/data/app.db", "C:/data/app.db")]
    [InlineData("sqlite:my%20file.db", "my file.db")]
    public async Task The_file_is_read(string url, string file)
    {
        await using var source = Source(url);

        Assert.EndsWith(file, ConnectionStrings.Read(source, "Data Source"), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "mode and cache of the URL map onto the driver's Mode and Cache")]
    [InlineData("mode=ro", "Mode", "ReadOnly")]
    [InlineData("mode=rw", "Mode", "ReadWrite")]
    [InlineData("mode=rwc", "Mode", "ReadWriteCreate")]
    [InlineData("mode=memory", "Mode", "Memory")]
    [InlineData("cache=shared", "Cache", "Shared")]
    [InlineData("cache=private", "Cache", "Private")]
    [InlineData("cache=default", "Cache", "Default")]
    public async Task The_query_options_map(string query, string keyword, string value)
    {
        await using var source = Source("sqlite:///tmp/query.db?" + query);

        Assert.Equal(value, ConnectionStrings.Read(source, keyword));
    }

    [Fact(DisplayName = "a URL with no query keeps the create mode, and both options can be given together")]
    public async Task The_default_mode_and_both_options()
    {
        await using var plain = Source("sqlite:///tmp/plain.db");
        await using var both = Source("sqlite:///tmp/both.db?mode=ro&cache=shared");

        Assert.Equal("ReadWriteCreate", ConnectionStrings.Read(plain, "Mode"));
        Assert.Equal("ReadOnly", ConnectionStrings.Read(both, "Mode"));
        Assert.Equal("Shared", ConnectionStrings.Read(both, "Cache"));
    }

    [Fact(DisplayName = "the typed options still apply to a database named by a URL")]
    public async Task Typed_options_apply()
    {
        await using var source = Source(Options("sqlite:///tmp/typed.db", o => { o.CommandTimeoutSeconds = 6; o.Pooling = false; }));

        Assert.Equal("6", ConnectionStrings.Read(source, "Default Timeout"));
        Assert.Equal("False", ConnectionStrings.Read(source, "Pooling"));
    }

    [Theory(DisplayName = "a sqlite URL that cannot be read, or has a host or a query option that is not mapped or not valid, is refused naming OrmLite:Url")]
    [InlineData("postgres://db.example/app", null)]
    [InlineData("not a url", null)]
    [InlineData("sqlite:///tmp/a.db#frag", null)]
    [InlineData("sqlite://host/tmp/a.db", null)]
    [InlineData("sqlite:///", null)]
    [InlineData("sqlite:///tmp/a.db?foo=1", "foo")]
    [InlineData("sqlite:///tmp/a.db?mode=sometimes", "mode")]
    [InlineData("sqlite:///tmp/a.db?cache=sometimes", "cache")]
    [InlineData("sqlite:///tmp/a.db?mode", "mode")]
    [InlineData("sqlite:///tmp/a.db?mode=ro&mode=rw", "mode")]
    [InlineData("sqlite:///tmp/a.db?=ro", null)]
    public void A_bad_url_is_refused(string url, string? key)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Source(url));

        Assert.Contains("OrmLite:Url", refused.Message, StringComparison.Ordinal);
        if (key is not null) Assert.Contains($"'{key}'", refused.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a Url beside another way to say where the database is, is refused naming both options")]
    [InlineData("ConnectionString")]
    [InlineData("Path")]
    [InlineData("Host")]
    [InlineData("Port")]
    [InlineData("Database")]
    [InlineData("Username")]
    [InlineData("Password")]
    public void A_url_and_another_connection_setting_are_refused(string other)
    {
        var options = Options("sqlite:///tmp/a.db", o =>
        {
            switch (other)
            {
                case "ConnectionString": o.ConnectionString = "Data Source=x.db"; break;
                case "Path": o.Path = "x.db"; break;
                case "Host": o.Host = "other"; break;
                case "Port": o.Port = 5432; break;
                case "Database": o.Database = "other"; break;
                case "Username": o.Username = "other"; break;
                default: o.Password = "other"; break;
            }
        });

        var refused = Assert.Throws<InvalidOperationException>(() => Source(options));

        Assert.Contains("OrmLite:Url", refused.Message, StringComparison.Ordinal);
        Assert.Contains("OrmLite:" + other, refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a blank Url is no Url, so Path decides")]
    public async Task A_blank_url_is_unset()
    {
        await using var source = Source(Options(" ", o => o.Path = "blank.db"));

        Assert.EndsWith("blank.db", ConnectionStrings.Read(source, "Data Source"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "settings bound from key and value pairs read the sqlite URL as well")]
    public async Task A_bound_url_is_read()
    {
        var options = ConnectionStrings.Bound(("Provider", "sqlite"), ("Url", "sqlite:///tmp/bound.db?mode=ro"));
        await using var source = Source(options);

        Assert.EndsWith("bound.db", ConnectionStrings.Read(source, "Data Source"), StringComparison.Ordinal);
        Assert.Equal("ReadOnly", ConnectionStrings.Read(source, "Mode"));
    }
}
