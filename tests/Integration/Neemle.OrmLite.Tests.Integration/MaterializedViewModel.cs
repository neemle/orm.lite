namespace Neemle.OrmLite.Tests.Integration;

// The base table of the materialized-view tests. The generator writes MvSourceOrm from it, as for any consumer.
[Table("mv_source")]
public sealed class MvSource
{
    [Key] public Guid Id { get; set; }

    public string Label { get; set; } = "";

    public int Rank { get; set; }
}
