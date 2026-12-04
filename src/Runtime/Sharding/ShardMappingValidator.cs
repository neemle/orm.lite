using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>Default-deny check of the descriptor a sharded table is bound to: only the plain table with a sole
/// caller-assigned <c>Guid</c> key and a non-null <c>long</c> routing column is accepted; each feature the restricted
/// point path cannot honour is refused by name, so nothing is silently bypassed.</summary>
internal static class ShardMappingValidator
{
    internal static (ColumnDescriptor Shard, ColumnDescriptor Id) Validate(
        EntityDescriptor d, string shardProperty, string idProperty)
    {
        ArgumentNullException.ThrowIfNull(d);
        Deny(d.IsView || d.IsMaterializedView, "a view cannot be sharded.");
        Deny(d.Soft is not null, "a soft-delete entity is not supported.");
        Deny(d.Version is not null, "a row-version entity is not supported.");
        Deny(d.KeyGenerated, "a database-generated key is not supported.");
        Deny(d.IsCompositeKey, "a composite key is not supported.");
        Deny(d.DiscriminatorColumn is not null, "a single-table family member is not supported.");
        Deny(d.Calculated.Count > 0, "a calculated column is not supported.");
        Deny(d.ManyToMany.Count > 0 || d.ForeignKeys.Count > 0 || d.OneToOnes.Count > 0 || d.LinkForeignKeys.Count > 0,
            "a relation or foreign key is not supported.");
        Deny(d.Columns.Any(c => c.Type == ColumnType.Json), "a JSON column is not supported.");
        var id = d.SoleKey;
        Deny(id is null || id.Property != idProperty || id.Type != ColumnType.Uuid || id.Nullable,
            "the primary key must be the one non-null Guid property named by the binding.");
        var shard = d.Columns.FirstOrDefault(c => c.Property == shardProperty);
        Deny(shard is null || shard.Key || shard.Nullable || shard.Type != ColumnType.Int64,
            "the routing property must be a non-null long that is not the key.");
        Deny(d.Columns.All(c => c.Key || c.Property == shardProperty),
            "the table needs a column besides its two keys.");
        return (shard!, id!);
    }

    private static void Deny(bool refused, string reason)
    {
        if (refused) throw new ShardingRefusedException(ShardingRefusalKind.UnsupportedMapping, "mapping", reason);
    }
}
