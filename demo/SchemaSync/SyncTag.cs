using Neemle.OrmLite;

namespace OrmLiteDemo;

[Table("demo_sync_tags")]
public sealed class SyncTag
{
    [Key] public Guid Id { get; set; }

    public string? Label { get; set; }
}
