using System.Data.Common;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit;

// A provider factory over the doubles, with the PostgreSQL provider (rendering only, no connection). The replica is
// the caller's data source, or a new double when only a replica connection string is set; the primary lanes share one
// log, so a test can tell which side a statement reached.
internal sealed class ReplicaFactory : IProviderFactory
{
    public const string ProviderId = "unit-replica";

    public static readonly ReplicaFactory Instance = new();

    public DriverLog Primary { get; } = new();

    public DriverSource? Created { get; private set; }

    public string Id => ProviderId;

    public ISqlProvider CreateProvider(OrmLiteOptions options) => PostgresProvider.Instance;

    public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) => new DriverSource("Host=primary", Primary);

    public DbDataSource? CreateReplicaDataSource(OrmLiteOptions options)
    {
        if (options.ReplicaDataSource is { } given) return given;
        if (options.ReplicaConnectionString is null) return null;
        return Created = new DriverSource(options.ReplicaConnectionString);
    }
}

// A third provider that does not route reads: it keeps the default of IProviderFactory.CreateReplicaDataSource.
internal sealed class NoReplicaFactory : IProviderFactory
{
    public const string ProviderId = "unit-no-replica";

    public static readonly NoReplicaFactory Instance = new();

    public string Id => ProviderId;

    public ISqlProvider CreateProvider(OrmLiteOptions options) => PostgresProvider.Instance;

    public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) => new DriverSource("Host=primary");
}
