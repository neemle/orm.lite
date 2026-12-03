using System.Data.Common;

namespace Neemle.OrmLite;

/// <summary>
/// The static binding of one generated entity to sharding: its generated descriptor, reader and values projection and
/// the two key reads. Validated once at <see cref="Create"/>; a descriptor the sharded point operations cannot honour
/// is refused with <see cref="ShardingRefusalKind.UnsupportedMapping"/>.
/// </summary>
public sealed class ShardBinding<T> where T : class
{
    private ShardBinding(EntityDescriptor descriptor, Func<DbDataReader, T> map, Func<T, object?[]> values,
        ShardKeys<T> keys, (ColumnDescriptor Shard, ColumnDescriptor Id) columns)
    {
        Descriptor = descriptor;
        Map = map;
        Values = values;
        ShardOf = keys.Shard;
        IdOf = keys.Id;
        ShardColumn = columns.Shard;
        IdColumn = columns.Id;
    }

    internal EntityDescriptor Descriptor { get; }

    internal Func<DbDataReader, T> Map { get; }

    internal Func<T, object?[]> Values { get; }

    internal Func<T, long> ShardOf { get; }

    internal Func<T, Guid> IdOf { get; }

    internal ColumnDescriptor ShardColumn { get; }

    internal ColumnDescriptor IdColumn { get; }

    /// <summary>Binds the generated <c>Descriptor</c>, <c>Map</c> and <c>Values</c> of an entity and its two key
    /// reads.</summary>
    public static ShardBinding<T> Create(
        EntityDescriptor descriptor, Func<DbDataReader, T> map, Func<T, object?[]> values, ShardKeys<T> keys)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(keys);
        var columns = ShardMappingValidator.Validate(descriptor, keys.ShardProperty, keys.IdProperty);
        if (PolicyReadHooks<T>.Snapshot is not null)
            throw new ShardingRefusedException(ShardingRefusalKind.UnsupportedMapping, "mapping",
                "an entity with a relation-loading policy is not supported.");
        return new ShardBinding<T>(descriptor, map, values, keys, columns);
    }

    /// <summary>The first migration of the table: its <c>CREATE TABLE</c> as the descriptor declares it.</summary>
    public ShardMigrationPlan Baseline(string version) => ShardMigrationPlan.Baseline(Descriptor, version);
}
