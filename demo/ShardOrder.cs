using Neemle.OrmLite;

namespace OrmLiteDemo;

// The entity of chapter 17ab (ShardingDemo.cs): one logical table whose rows live in several SQLite files. Customer is the
// routing key (a long) and Id the caller-assigned Guid key. The table is not created by the generated baseline
// (Managed = false): the sharded migration creates it in every file.
[Table("shard_orders", Managed = false)]
public sealed class ShardOrder
{
    [Key] public Guid Id { get; set; }

    public long Customer { get; set; }

    public string Note { get; set; } = "";
}
