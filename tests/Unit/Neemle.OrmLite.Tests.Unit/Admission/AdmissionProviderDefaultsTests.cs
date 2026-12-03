using System.Data.Common;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// ORML-142 S10 (AC-142-10 numbers, the Npgsql assumption): SQLite allows one connection per database whatever the lane,
// and PostgreSQL allows as many connections as the pool's Maximum Pool Size, read from the connection string of the data
// source the factory creates (which is what NpgsqlDataSource.ConnectionString keeps; this class names no driver type, so
// the Npgsql data source comes from the factory). The answer is a function of the source alone.
public sealed class AdmissionProviderDefaultsTests
{
    private const string Server = "Host=db.example;Database=app;Username=u;Password=p;";

    private static async Task<int?> PostgresDefault(OrmLiteOptions options)
    {
        await using var source = PostgresProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        return PostgresProviderFactory.Instance.DefaultMaxActive(source);
    }

    private static Task<int?> PostgresDefault(string connectionString, Action<OrmLiteOptions>? configure = null)
    {
        var options = new OrmLiteOptions { Provider = "postgres", ConnectionString = connectionString };
        configure?.Invoke(options);
        return PostgresDefault(options);
    }

    [Fact(DisplayName = "SQLite allows one connection per database, shared by every lane and context of that database")]
    public async Task Sqlite_is_one_per_database()
    {
        await using var source = SqliteProviderFactory.Instance.CreateDataSource(
            new OrmLiteOptions { Provider = "sqlite", ConnectionString = "Data Source=admission-defaults.db" }, DbLaneKind.Request);

        Assert.Equal(1, SqliteProviderFactory.Instance.DefaultMaxActive(source));
        Assert.True(SqliteProviderFactory.Instance.AdmissionPerDatabase);
    }

    [Fact(DisplayName = "PostgreSQL reports the Maximum Pool Size of the connection string the data source keeps, with a timeout beside it")]
    public async Task Postgres_reads_the_pool_size_from_the_data_source()
    {
        Assert.Equal(2, await PostgresDefault(Server + "Maximum Pool Size=2;Timeout=1"));
        Assert.Equal(7, await PostgresDefault(Server + "MaxPoolSize=7"));
        Assert.False(((IProviderFactory)PostgresProviderFactory.Instance).AdmissionPerDatabase);
    }

    [Fact(DisplayName = "PostgreSQL reports the pool size set through OrmLiteOptions.MaxPoolSize, and the driver's default of 100 when none is named")]
    public async Task Postgres_reports_the_option_and_the_default()
    {
        Assert.Equal(9, await PostgresDefault(Server.TrimEnd(';'), o => o.MaxPoolSize = 9));
        Assert.Equal(100, await PostgresDefault(Server));
    }

    [Fact(DisplayName = "PostgreSQL reports no default limit where there is no pool: Pooling=false, from the string or from the option")]
    public async Task Postgres_without_a_pool_reports_none()
    {
        Assert.Null(await PostgresDefault(Server + "Pooling=false;Maximum Pool Size=5"));
        Assert.Null(await PostgresDefault(Server + "Maximum Pool Size=5", o => o.Pooling = false));
    }

    [Fact(DisplayName = "PostgreSQL reports the one Maximum Pool Size of a multi-host connection string, which is never above one host's pool")]
    public async Task Postgres_multi_host_reports_its_pool_size()
    {
        Assert.Equal(3, await PostgresDefault("Host=a.example,b.example;Database=app;Username=u;Maximum Pool Size=3"));
    }

    [Theory(DisplayName = "a connection string that cannot be read gives no default limit and never throws")]
    [InlineData("not a connection string")]
    [InlineData("Host=h;Maximum Pool Size=many")]
    [InlineData("%%%;;==")]
    public void An_unreadable_string_reports_none(string unreadable)
    {
        var source = new UnreadableSource(unreadable);

        Assert.Null(PostgresProviderFactory.Instance.DefaultMaxActive(source));
    }

    [Fact(DisplayName = "the default is a pure function of the data source: the same value twice, and from two sources built from one string")]
    public async Task The_default_is_a_pure_function_of_the_source()
    {
        var options = new OrmLiteOptions { Provider = "postgres", ConnectionString = Server + "Maximum Pool Size=4" };
        await using var one = PostgresProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        await using var two = PostgresProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Background);

        Assert.Equal(4, PostgresProviderFactory.Instance.DefaultMaxActive(one));
        Assert.Equal(4, PostgresProviderFactory.Instance.DefaultMaxActive(one));
        Assert.Equal(PostgresProviderFactory.Instance.DefaultMaxActive(one), PostgresProviderFactory.Instance.DefaultMaxActive(two));
        var path = new OrmLiteOptions { Provider = "sqlite", ConnectionString = "Data Source=admission-pure.db" };
        await using var file = SqliteProviderFactory.Instance.CreateDataSource(path, DbLaneKind.Request);
        await using var again = SqliteProviderFactory.Instance.CreateDataSource(path, DbLaneKind.Background);
        Assert.Equal(SqliteProviderFactory.Instance.DefaultMaxActive(file), SqliteProviderFactory.Instance.DefaultMaxActive(again));
    }

    private sealed class UnreadableSource(string connectionString) : DbDataSource
    {
        public override string ConnectionString => connectionString;

        protected override DbConnection CreateDbConnection() => throw new NotSupportedException();
    }
}
