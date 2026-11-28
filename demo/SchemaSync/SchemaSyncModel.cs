// What this file shows
//   The model the `schema-sync` case brings a development database up to: the generated descriptors of two [Table]
//   classes (SyncItem gained a nullable Note; SyncTag is new). The database the case starts from was deployed from an
//   older model, written here by hand as the descriptor the generator wrote before Note existed.

using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

[Table("demo_sync_items")]
public sealed class SyncItem
{
    [Key] public Guid Id { get; set; }

    public string Title { get; set; } = "";

    public string? Note { get; set; }
}

[Table("demo_sync_tags")]
public sealed class SyncTag
{
    [Key] public Guid Id { get; set; }

    public string? Label { get; set; }
}

internal static class SchemaSyncModel
{
    internal const string Token = "demo_schema_sync";

    // The current model: what the code declares today.
    internal static OrmSchema Current() => OrmSchema.Of(Token, SyncItemOrm.Descriptor, SyncTagOrm.Descriptor);

    // The model the database was deployed from: demo_sync_items without Note, and no demo_sync_tags.
    internal static OrmSchema Deployed() => OrmSchema.Of(Token, EntityDescriptor.Of("SyncItem", "demo_sync_items", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("Title", "title", ColumnType.Text, false, false));

    // A model that would need a destructive change: demo_sync_items without Title.
    internal static OrmSchema Destructive() => OrmSchema.Of(Token, EntityDescriptor.Of("SyncItem", "demo_sync_items", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("Note", "note", ColumnType.Text, true, false));
}
