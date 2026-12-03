namespace Neemle.OrmLite;

/// <summary>Why a sharding call was refused; each kind is distinct so a caller can branch on it without reading
/// text.</summary>
public enum ShardingRefusalKind
{
    /// <summary>The provider of the slots does not implement the optional sharding port (PostgreSQL and old
    /// providers).</summary>
    UnsupportedProvider,

    /// <summary>The layout is invalid: too few slots, a gap or a duplicate index, an empty set id, mixed providers or a
    /// non-location option that sharding does not carry.</summary>
    InvalidLayout,

    /// <summary>The mapped entity has a shape the sharded point operations cannot honour.</summary>
    UnsupportedMapping,

    /// <summary>The host is outside the admitted file-identity profile, so no file was touched.</summary>
    UnsupportedProfile,

    /// <summary>A location or file is outside the approved directory, an alias of another slot, a link, a sidecar of
    /// another slot or otherwise not the plain file it must be.</summary>
    UnsafeLocation,

    /// <summary>A file is not the one the layout names: another set, slot, routing version or shard count, a missing
    /// stamp, or a file that was replaced since it was admitted.</summary>
    IdentityMismatch,

    /// <summary>The slot's file is missing or unavailable; ordinary access never creates it.</summary>
    UnavailableShard,

    /// <summary>The key is missing or outside its declared domain.</summary>
    InvalidKey,

    /// <summary>The migration plan names more than the declared table or an operation the sharded path
    /// refuses.</summary>
    InvalidMigrationPlan,

    /// <summary>The sharded table was disposed.</summary>
    Disposed,
}
