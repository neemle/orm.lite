using System.Data.Common;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// Provenance: (item ORML-142, pass FULL, round 1), cross-agent attack review.
// ORML-142 (attack review): DefaultMaxActive is public, documented never to throw, and is called by OrmLite.OpenAsync on
// a caller-supplied OrmLiteOptions.ReplicaDataSource that the Postgres factory never validated. The catch names four
// exception types, so any other type the driver's builder raises escapes and kills the context.
public sealed class AdmissionUnreadablePoolTests
{
    [Theory(DisplayName = "a pool size the driver cannot hold is reported as no limit, not as an exception that escapes DefaultMaxActive")]
    [InlineData("Host=replica.example;Database=app;Username=u;Maximum Pool Size=2147483648")]
    [InlineData("Host=replica.example;Database=app;Username=u;Maximum Pool Size=99999999999999")]
    [InlineData("Host=replica.example;Database=app;Username=u;Timeout=99999999999")]
    public void A_pool_size_the_driver_cannot_hold_reports_none(string connectionString)
    {
        Exception? escaped = null;
        int? limit = null;
        try
        {
            limit = PostgresProviderFactory.Instance.DefaultMaxActive(new ForeignSource(connectionString));
        }
        catch (Exception failure)
        {
            escaped = failure;
        }

        Assert.True(escaped is null,
            "DefaultMaxActive promises it never throws and a string it cannot read gives no limit, but it threw "
            + escaped?.GetType().Name);
        Assert.Null(limit);
    }

    // A data source the caller built, which is exactly what OrmLiteOptions.ReplicaDataSource hands the factory. No
    // driver connection is created: only the connection-string parse runs.
    private sealed class ForeignSource(string connectionString) : DbDataSource
    {
        public override string ConnectionString => connectionString;

        protected override DbConnection CreateDbConnection() => throw new NotSupportedException();
    }
}
