using Neemle.OrmLite;

namespace OrmLiteDemo;

[Table("demo_sync_items")]
public sealed class SyncItem
{
    [Key] public Guid Id { get; set; }

    public string Title { get; set; } = "";

    public string? Note { get; set; }
}
