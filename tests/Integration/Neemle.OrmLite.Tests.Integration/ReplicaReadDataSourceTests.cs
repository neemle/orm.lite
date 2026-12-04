using System.Data;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-131: ctx.ForReads() is a context over the configured replica for plain queries; everything that writes, locks
// or begins a unit of work is refused there before any connection opens, and the normal context stays the primary.
public sealed class ReplicaReadDataSourceTests
{
    [Fact(DisplayName = "SQLite: configuring a replica is a configuration error at OrmLite.OpenAsync")]
    public async Task Sqlite_refuses_a_replica()
    {
        SqliteProviderFactory.Register();
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = "sqlite",
            Path = Path.Combine(Path.GetTempPath(), "never-created-" + Guid.NewGuid().ToString("N") + ".db"),
            ReplicaConnectionString = "Data Source=replica.db",
        }));
        Assert.Contains("'sqlite' does not route reads to a replica", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PostgreSQL builds the replica from the connection string with the Pooling option, or takes the caller's data source")]
    public async Task Postgres_replica_data_source()
    {
        var factory = PostgresProviderFactory.Instance;
        await using var given = factory.CreateDataSource(new OrmLiteOptions { ConnectionString = "Host=given" }, DbLaneKind.Request);

        Assert.Same(given, factory.CreateReplicaDataSource(new OrmLiteOptions { ReplicaDataSource = given }));
        Assert.Null(factory.CreateReplicaDataSource(new OrmLiteOptions()));
        Assert.Null(factory.CreateReplicaDataSource(new OrmLiteOptions { ReplicaConnectionString = "  " }));
        await using var plain = factory.CreateReplicaDataSource(new OrmLiteOptions { ReplicaConnectionString = "Host=replica;Database=r" })!;
        Assert.Contains("Host=replica", plain.ConnectionString, StringComparison.Ordinal);
        Assert.DoesNotContain("Pooling", plain.ConnectionString, StringComparison.Ordinal);
        await using var unpooled = factory.CreateReplicaDataSource(new OrmLiteOptions { ReplicaConnectionString = "Host=replica", Pooling = false })!;
        Assert.Contains("Pooling=False", unpooled.ConnectionString, StringComparison.Ordinal);
    }
}
