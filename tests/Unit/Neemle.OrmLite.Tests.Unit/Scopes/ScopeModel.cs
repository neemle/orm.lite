using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Scopes;

public sealed record ScopePlain(long Id, string Name);

public sealed record ScopeSoft(long Id, string Name, DateTime? DeletedAt);

public sealed record ScopeVersioned(long Id, string Name, DateTime? DeletedAt);

public sealed record ScopeDoc(Guid Id, Guid TenantId, string Title, DateTime? DeletedAt);

public sealed record ScopeNode(long Id, long? ParentId, string Name, DateTime? DeletedAt);

public sealed record ScopeChild(Guid Id, Guid ParentId);

internal static class ScopeModel
{
    internal static readonly EntityDescriptor Doc = EntityDescriptor.Of(typeof(ScopeDoc).FullName!, "scope_docs", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("TenantId", "tenant_id", ColumnType.Uuid, false, false)
        .Property("Title", "title", ColumnType.Text, false, false)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .SoftDelete("DeletedAt", "deleted_at", "scope_doc")
        .Tenant("tenant_id")
        .History(RowHistoryMode.Orm);

    internal static readonly EntityDescriptor Child = EntityDescriptor.Of(typeof(ScopeChild).FullName!, "scope_children", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("ParentId", "parent_id", ColumnType.Uuid, false, false)
        .ForeignKey(new ForeignKeyDescriptor("fk_scope_child_doc", "parent_id", new ForeignKeyTarget("scope_docs", "id"), ReferentialAction.Cascade));

    static ScopeModel()
    {
        OrmMeta.Register<ScopeDoc>(Doc);
        OrmMeta.Register<ScopeNode>(EntityDescriptor.Of(typeof(ScopeNode).FullName!, "scope_nodes", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("ParentId", "parent_id", ColumnType.Int64, true, false)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .SoftDelete("DeletedAt", "deleted_at", "scope_node")
            .History(RowHistoryMode.Orm));
        OrmMeta.Register<ScopePlain>(EntityDescriptor.Of(typeof(ScopePlain).FullName!, "scope_plain", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Name", "name", ColumnType.Text, false, false));
        OrmMeta.Register<ScopeSoft>(EntityDescriptor.Of(typeof(ScopeSoft).FullName!, "scope_soft", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .SoftDelete("DeletedAt", "deleted_at", "scope_soft"));
        OrmMeta.Register<ScopeVersioned>(EntityDescriptor.Of(typeof(ScopeVersioned).FullName!, "scope_versioned", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .SoftDelete("DeletedAt", "deleted_at", "scope_versioned")
            .History(RowHistoryMode.Orm));
    }

    internal static IEnumerable<object[]> Providers() => [[nameof(SqliteProvider)], [nameof(PostgresProvider)]];

    internal static ISqlProvider Provider(string name) =>
        name == nameof(SqliteProvider) ? SqliteProvider.Instance : PostgresProvider.Instance;

    internal static OrmContext Context(string name) => new(new ScriptedDataSource(), Provider(name));

    internal static Query<T> Query<T>(string name) where T : class => new(Context(name), static (DbDataReader _) => default!);

    internal static Statement Compile(string name, Node tree, QueryScope scope, StatementKind kind = StatementKind.Read) =>
        StatementCompiler.Compile(tree, Provider(name), kind, null, scope);
}
