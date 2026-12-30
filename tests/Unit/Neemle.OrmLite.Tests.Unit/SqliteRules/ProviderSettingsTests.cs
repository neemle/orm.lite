using System.Data.Common;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SqliteRules;

public sealed class ProviderSettingsTests
{
    [Theory(DisplayName = "an option that does not apply to the sqlite provider is refused by name")]
    [InlineData("Host")]
    [InlineData("Port")]
    [InlineData("Database")]
    [InlineData("Username")]
    [InlineData("Password")]
    public void Foreign_options_are_refused_for_sqlite(string option)
    {
        var options = new OrmLiteOptions { Provider = "sqlite", Path = "x.db" };
        switch (option)
        {
            case "Host": options.Host = "h"; break;
            case "Port": options.Port = 1; break;
            case "Database": options.Database = "d"; break;
            case "Username": options.Username = "u"; break;
            case "Password": options.Password = "p"; break;
        }

        var refusal = Assert.Throws<InvalidOperationException>(() => SqliteProviderFactory.ConnectionStringOf(options));

        Assert.Contains($"OrmLite:{option}", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the sqlite provider needs a path or a connection string, and refuses a timeout that would wait forever")]
    public void Sqlite_settings_are_validated()
    {
        Assert.Contains("OrmLite:Path", Assert.Throws<InvalidOperationException>(() => SqliteProviderFactory.ConnectionStringOf(new OrmLiteOptions())).Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => SqliteProviderFactory.ConnectionStringOf(new OrmLiteOptions { Path = "x.db", BusyTimeoutSeconds = 0 }));
        Assert.Throws<InvalidOperationException>(() => SqliteProviderFactory.ConnectionStringOf(new OrmLiteOptions { Path = "x.db", BusyTimeoutSeconds = -3 }));
    }

    [Fact(DisplayName = "the postgres connection string is built from discrete settings, and options that do not apply are refused")]
    public void The_postgres_connection_string_is_built()
    {
        var builder = new DbConnectionStringBuilder { ConnectionString = PostgresProviderFactory.ConnectionStringOf(
            new OrmLiteOptions { Host = "db.example", Port = 5433, Database = "app", Username = "u", Password = "p", Pooling = false }) };

        Assert.Equal("db.example", builder["Host"]);
        Assert.Equal("5433", builder["Port"]);
        Assert.Equal("app", builder["Database"]);
        Assert.Equal("u", builder["Username"]);
        Assert.False(bool.Parse((string)builder["Pooling"]));
        Assert.Throws<InvalidOperationException>(() => PostgresProviderFactory.ConnectionStringOf(new OrmLiteOptions { Host = "h", Path = "x" }));
        Assert.Throws<InvalidOperationException>(() => PostgresProviderFactory.ConnectionStringOf(new OrmLiteOptions { Host = "h", BusyTimeoutSeconds = 3 }));
        Assert.Contains("OrmLite:Host", Assert.Throws<InvalidOperationException>(() => PostgresProviderFactory.ConnectionStringOf(new OrmLiteOptions())).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an explicit postgres connection string is the base, and a discrete setting overrides it")]
    public void Postgres_settings_override_the_connection_string()
    {
        var builder = new DbConnectionStringBuilder { ConnectionString = PostgresProviderFactory.ConnectionStringOf(
            new OrmLiteOptions { ConnectionString = "Host=a;Database=one", Database = "two" }) };

        Assert.Equal("a", builder["Host"]);
        Assert.Equal("two", builder["Database"]);
    }


    [Fact(DisplayName = "the sqlite connection string carries foreign keys, recursive triggers and a finite timeout, and honours the options")]
    public void The_sqlite_connection_string_is_complete()
    {
        var builder = Parsed(new OrmLiteOptions { Path = "x.db", BusyTimeoutSeconds = 7, Pooling = false });

        Assert.Equal("x.db", (string)builder["Data Source"]);
        Assert.True(bool.Parse((string)builder["Foreign Keys"]));
        Assert.True(bool.Parse((string)builder["Recursive Triggers"]));
        Assert.Equal("7", (string)builder["Default Timeout"]);
        Assert.False(bool.Parse((string)builder["Pooling"]));
        Assert.Equal("ReadWriteCreate", (string)builder["Mode"]);
        Assert.Equal("30", (string)Parsed(new OrmLiteOptions { Path = "x.db" })["Default Timeout"]);
    }

    [Fact(DisplayName = "an explicit connection string is kept")]
    public void An_explicit_connection_string_is_kept()
    {
        var kept = Parsed(new OrmLiteOptions { ConnectionString = "Data Source=y.db;Default Timeout=9;Foreign Keys=False" });

        Assert.Equal("9", (string)kept["Default Timeout"]);
        Assert.False(bool.Parse((string)kept["Foreign Keys"]));
    }

    private static DbConnectionStringBuilder Parsed(OrmLiteOptions options) =>
        new() { ConnectionString = SqliteProviderFactory.ConnectionStringOf(options) };
}
