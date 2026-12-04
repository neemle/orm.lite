namespace Neemle.OrmLite.Sqlite;

/// <summary>The optional sharding port of the SQLite provider; PostgreSQL has none.</summary>
public sealed partial class SqliteProviderFactory : IShardingProvider
{
    public ValueTask<IShardSlots> AdmitAsync(ShardSnapshot snapshot, CancellationToken ct) =>
        AdmitAsync(snapshot, LinuxShardProbe.Instance, ct);

    internal static ValueTask<IShardSlots> AdmitAsync(
        ShardSnapshot snapshot, ISqliteShardProbe probe, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ct.ThrowIfCancellationRequested();
        if (!string.Equals(snapshot.Provider, Instance.Id, StringComparison.OrdinalIgnoreCase))
            throw new ShardingRefusedException(ShardingRefusalKind.InvalidLayout, "provider",
                "the slots name another provider.");
        var admission = SqliteShardAdmission.Admit(probe, snapshot);
        return ValueTask.FromResult<IShardSlots>(new SqliteShardSlots(snapshot, admission));
    }
}
