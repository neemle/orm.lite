namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

internal sealed record InventoryRow
{
    public required string Id { get; init; }

    public required string Kind { get; init; }

    public required string Name { get; init; }

    public required string Docs { get; init; }

    public required string Chapters { get; init; }

    public required string Surface { get; init; }

    public required string Exception { get; init; }

    public required string Evidence { get; init; }
}
