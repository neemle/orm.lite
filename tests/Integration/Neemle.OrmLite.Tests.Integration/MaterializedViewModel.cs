namespace Neemle.OrmLite.Tests.Integration;

// The base table of the materialized-view tests. The generator writes MvSourceOrm from it, as for any consumer.
[Table("mv_source")]
public sealed class MvSource
{
    [Key] public Guid Id { get; set; }

    public string Label { get; set; } = "";

    public int Rank { get; set; }
}

// A materialized view over mv_source: its rows are stored and change only on RefreshMaterializedViewAsync.
[View("mv_snapshot", Materialized = true)]
public sealed class MvSnapshot
{
    public Guid Id { get; set; }

    public string Label { get; set; } = "";
}

// An ordinary view over the same table, for the contrast.
[View("mv_plain")]
public sealed class MvPlain
{
    public Guid Id { get; set; }

    public string Label { get; set; } = "";
}
