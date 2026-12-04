namespace Neemle.OrmLite;

/// <summary>Validates a <see cref="ShardLayout"/> and copies it, field by field, into an immutable
/// <see cref="ShardSnapshot"/>. OrmLiteOptions is mutable and has no copy method, so the location subset is copied here
/// and every other option that is set is refused by name (never by value).</summary>
internal static class ShardSnapshots
{
    internal static ShardSnapshot Freeze(ShardLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        Require(layout.SetId != Guid.Empty, "the set id is empty.");
        Require(layout.RoutingVersion >= 1, "the routing version is below 1.");
        Require(!string.IsNullOrWhiteSpace(layout.ApprovedDirectory), "the approved directory is empty.");
        var slots = (layout.Slots ?? throw Refused("there is no slot list.")).ToList();
        Require(slots.Count >= 2, "a layout needs at least two slots.");
        Require(slots.All(s => s is not null && s.Location is not null), "a slot has no location.");
        var ordered = slots.OrderBy(s => s.Index).ToList();
        for (var i = 0; i < ordered.Count; i++)
            Require(ordered[i].Index == i, "slot indexes must be distinct and run 0..N-1 without a gap.");
        var locations = ordered.Select(Copy).ToList();
        var provider = locations[0].Provider;
        Require(locations.All(l => string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase)),
            "every slot must use the same provider.");
        return new ShardSnapshot(layout.SetId, layout.RoutingVersion, layout.ApprovedDirectory, provider, locations);
    }

    private static ShardLocation Copy(ShardSlot slot)
    {
        var options = slot.Location;
        RefuseOtherOptions(options);
        Require(!string.IsNullOrWhiteSpace(options.Provider), "a slot names no provider.");
        return new ShardLocation(slot.Index, options.Provider!.Trim(), options.Path, options.ConnectionString,
            options.Url);
    }

    private static void RefuseOtherOptions(OrmLiteOptions options)
    {
        (string Name, bool Set)[] others =
        [
            (nameof(options.Host), options.Host is not null), (nameof(options.Port), options.Port is not null),
            (nameof(options.Database), options.Database is not null),
            (nameof(options.Username), options.Username is not null),
            (nameof(options.Password), options.Password is not null),
            (nameof(options.Pooling), options.Pooling is not null),
            (nameof(options.MaxPoolSize), options.MaxPoolSize is not null),
            (nameof(options.MinPoolSize), options.MinPoolSize is not null),
            (nameof(options.ApplicationName), options.ApplicationName is not null),
            (nameof(options.CommandTimeoutSeconds), options.CommandTimeoutSeconds is not null),
            (nameof(options.BusyTimeoutSeconds), options.BusyTimeoutSeconds is not null),
            (nameof(options.ReplicaConnectionString), options.ReplicaConnectionString is not null),
            (nameof(options.ReplicaDataSource), options.ReplicaDataSource is not null),
            (nameof(options.Diagnostics) + ".Sink", options.Diagnostics.Sink is not null),
            (nameof(options.Admission), options.Admission.Request.MaxActive is not null
                || options.Admission.Background.MaxActive is not null),
        ];
        foreach (var (name, set) in others)
            Require(!set, "the option " + name + " is not part of a shard location and must stay unset.");
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw Refused(reason);
    }

    private static ShardingRefusedException Refused(string reason) =>
        new(ShardingRefusalKind.InvalidLayout, "layout", reason);
}
