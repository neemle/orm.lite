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

    [Theory(DisplayName = "a connection string that cannot be read gives no default limit and never throws")]
    [InlineData("not a connection string")]
    [InlineData("Host=h;Maximum Pool Size=many")]
    [InlineData("%%%;;==")]
    public void An_unreadable_string_reports_none(string unreadable)
    {
        var source = new UnreadableSource(unreadable);

        Assert.Null(PostgresProviderFactory.Instance.DefaultMaxActive(source));
    }

    private sealed class UnreadableSource(string connectionString) : DbDataSource
    {
        public override string ConnectionString => connectionString;

        protected override DbConnection CreateDbConnection() => throw new NotSupportedException();
    }
}
