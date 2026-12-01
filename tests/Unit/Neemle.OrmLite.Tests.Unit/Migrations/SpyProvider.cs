using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// PostgreSQL as it renders, with the migration hook replaced by one that records the options it was handed (into the
// same log the driver double writes, so the order against BEGIN and the commands is visible) and a capability level the
// test chooses. It begins the transaction the ordinary way.
internal sealed class SpyProvider(UnitLog log, Support level) : ISqlProvider
{
    private readonly ISqlProvider _inner = Postgres.PostgresProvider.Instance;

    public List<MigrationOptions> Handed { get; } = [];

    public string Id => _inner.Id;

    public CapabilitySet Capabilities => _inner.Capabilities.With(Capability.MigrationTimeouts, level);

    public IMigrationPlanner? Planner => _inner.Planner;

    public ISerializer CreateSerializer() => _inner.CreateSerializer();

    public Node Lower(Node tree) => _inner.Lower(tree);

    public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
        _inner.StampActorAsync(connection, actor, ct);

    public async ValueTask<ProviderTransaction> BeginMigrationUnitAsync(
        DbConnection connection, DbDataSource source, MigrationOptions options, CancellationToken ct = default)
    {
        Handed.Add(options);
        log.Lines.Add("HOOK");
        return new(await connection.BeginTransactionAsync(ct), null);
    }
}

// A provider that states a level for MigrationTimeouts and implements nothing of the hook: the default member refuses.
internal sealed class HooklessProvider : ISqlProvider
{
    private readonly ISqlProvider _inner = Postgres.PostgresProvider.Instance;

    public string Id => _inner.Id;

    public CapabilitySet Capabilities => _inner.Capabilities;

    public ISerializer CreateSerializer() => _inner.CreateSerializer();

    public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
        _inner.StampActorAsync(connection, actor, ct);
}
