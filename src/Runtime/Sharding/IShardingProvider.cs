namespace Neemle.OrmLite;

/// <summary>
/// The optional provider port behind <see cref="OrmLite.OpenShardedAsync{T}"/>, implemented by a provider's <see
/// cref="IProviderFactory"/>. A provider that does not implement it (PostgreSQL and every provider written before this
/// port existed) has the call refused with <see cref="ShardingRefusalKind.UnsupportedProvider"/> before any file or
/// connection is touched; no existing provider interface gained a member.
/// </summary>
public interface IShardingProvider
{
    /// <summary>
    /// Validates the provider's profile and every location of <paramref name="snapshot"/> (the approved directory, the
    /// shape of each file name, aliases between slots, the identity of each existing file) before any database is
    /// opened, and returns the slot source. It creates nothing.
    /// </summary>
    ValueTask<IShardSlots> AdmitAsync(ShardSnapshot snapshot, CancellationToken ct);
}
