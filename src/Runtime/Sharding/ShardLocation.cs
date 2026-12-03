namespace Neemle.OrmLite;

/// <summary>The frozen copy of one slot's location: the provider id and the location options as the host gave
/// them.</summary>
public sealed record ShardLocation(int Index, string Provider, string? Path, string? ConnectionString, string? Url);
