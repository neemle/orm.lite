namespace Neemle.OrmLite;

/// <summary>
/// The immutable copy of a <see cref="ShardLayout"/> that routing and the provider use: slots in index order, one provider
/// id, the approved directory. Nothing the host changes afterwards reaches it.
/// </summary>
public sealed record ShardSnapshot(
    Guid SetId, int RoutingVersion, string ApprovedDirectory, string Provider, IReadOnlyList<ShardLocation> Locations)
{
    public int Count => Locations.Count;

    /// <summary>The opaque, stable identifier of a slot that diagnostics may carry.</summary>
    public static string IdOf(int index) => "slot-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
