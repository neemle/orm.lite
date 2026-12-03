namespace Neemle.OrmLite;

public static partial class OrmLite
{
    /// <summary>
    /// Opens one logical table whose rows live in the files of <paramref name="layout"/>. The layout and the provider
    /// are validated and every existing file is identified before anything is read or written; no file is created (that
    /// is <see cref="ShardedTable{T}.MigrateAsync"/>'s explicit step). A provider without sharding support, such as
    /// PostgreSQL, refuses with <see cref="ShardingRefusalKind.UnsupportedProvider"/> before any connection opens.
    /// </summary>
    public static async Task<ShardedTable<T>> OpenShardedAsync<T>(
        ShardLayout layout, ShardBinding<T> binding, CancellationToken ct = default) where T : class
    {
        ArgumentNullException.ThrowIfNull(binding);
        var snapshot = ShardSnapshots.Freeze(layout);
        var factory = ProviderRegistry.Resolve(new OrmLiteOptions { Provider = snapshot.Provider });
        if (factory is not IShardingProvider port)
            throw new ShardingRefusedException(ShardingRefusalKind.UnsupportedProvider, "provider",
                $"provider '{factory.Id}' does not support sharding rows across files.");
        var slots = await port.AdmitAsync(snapshot, ct);
        return new ShardedTable<T>(slots, binding, snapshot);
    }
}
