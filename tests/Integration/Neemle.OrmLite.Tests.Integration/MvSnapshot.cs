namespace Neemle.OrmLite.Tests.Integration;

// A materialized view over mv_source: its rows are stored and change only on RefreshMaterializedViewAsync.
[View("mv_snapshot", Materialized = true)]
public sealed class MvSnapshot
{
    public Guid Id { get; set; }

    public string Label { get; set; } = "";
}
