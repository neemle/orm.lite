using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// <summary>Hand-built descriptors of the write shapes, the way the generator emits them.</summary>
internal static class Shapes
{
    internal static EntityDescriptor Line() => EntityDescriptor.Of("Line", "lines", true)
        .Property("Code", "code", ColumnType.Text, false, true)
        .Property("OrderId", "order_id", ColumnType.Uuid, false, true)
        .Property("Qty", "qty", ColumnType.Int32, false, false)
        .CompositeKey("OrderId", "Code");

    internal static EntityDescriptor Counter() => EntityDescriptor.Of("Counter", "counters", true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("Name", "name", ColumnType.Text, false, false)
        .GeneratedKey();

    internal static EntityDescriptor Doc() => EntityDescriptor.Of("Doc", "docs", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("Version", "version", ColumnType.Int64, false, false)
        .Property("Title", "title", ColumnType.Text, false, false)
        .RowVersion("Version");

    internal static EntityDescriptor SoftDoc() => EntityDescriptor.Of("SoftDoc", "soft_docs", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("Version", "version", ColumnType.Int64, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .RowVersion("Version")
        .SoftDelete("DeletedAt", "deleted_at", "soft_doc");

    internal static EntityDescriptor Plain() => EntityDescriptor.Of("Plain", "plain", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("Name", "name", ColumnType.Text, false, false);

    internal static Statement Pg(Node tree) => StatementCompiler.Compile(tree, Postgres.PostgresProvider.Instance, StatementKind.Write);

    internal static Statement Lite(Node tree) =>
        StatementCompiler.Compile(tree, new Sqlite.SqliteProvider(TimeSpan.FromSeconds(1)), StatementKind.Write);
}
