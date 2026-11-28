namespace Neemle.OrmLite;

[AttributeUsage(AttributeTargets.Class)]
public sealed class ViewAttribute : Attribute
{
    public ViewAttribute(string name) { }

    // A materialized view stores its rows: the migration creates it with CREATE MATERIALIZED VIEW and the rows change
    // only when RefreshMaterializedViewAsync runs. Reads go through the same generated Query and Map as any view.
    public bool Materialized { get; set; }
}
