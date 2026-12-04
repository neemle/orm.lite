namespace Neemle.OrmLite;

/// <summary>
/// The declared topology of one sharded table: a set identity, a routing version, the one approved private directory
/// that holds every file, and at least two slots numbered 0..N-1. A row goes to slot <c>key % N</c> (never negative).
/// The layout is copied when the table opens; changing it afterwards changes nothing that is open.
/// </summary>
public sealed record ShardLayout(
    Guid SetId, int RoutingVersion, string ApprovedDirectory, IReadOnlyList<ShardSlot> Slots);
