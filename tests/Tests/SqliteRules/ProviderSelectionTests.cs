using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.SqliteRules;

public sealed class ProviderSelectionTests
{
    public ProviderSelectionTests()
    {
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
    }

    [Fact(DisplayName = "the postgres connection string is built from discrete settings, and options that do not apply are refused")]
    public void The_postgres_connection_string_is_built()
    {
        var builder = new NpgsqlConnectionStringBuilder(PostgresProviderFactory.ConnectionStringOf(
            new OrmLiteOptions { Host = "db.example", Port = 5433, Database = "app", Username = "u", Password = "p", Pooling = false }));

        Assert.Equal("db.example", builder.Host);
        Assert.Equal(5433, builder.Port);
        Assert.Equal("app", builder.Database);
        Assert.Equal("u", builder.Username);
        Assert.False(builder.Pooling);
        Assert.Throws<InvalidOperationException>(() => PostgresProviderFactory.ConnectionStringOf(new OrmLiteOptions { Host = "h", Path = "x" }));
        Assert.Throws<InvalidOperationException>(() => PostgresProviderFactory.ConnectionStringOf(new OrmLiteOptions { Host = "h", BusyTimeoutSeconds = 3 }));
        Assert.Contains("OrmLite:Host", Assert.Throws<InvalidOperationException>(() => PostgresProviderFactory.ConnectionStringOf(new OrmLiteOptions())).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an explicit postgres connection string is the base, and a discrete setting overrides it")]
    public void Postgres_settings_override_the_connection_string()
    {
        var builder = new NpgsqlConnectionStringBuilder(PostgresProviderFactory.ConnectionStringOf(
            new OrmLiteOptions { ConnectionString = "Host=a;Database=one", Database = "two" }));

        Assert.Equal("a", builder.Host);
        Assert.Equal("two", builder.Database);
    }
}
