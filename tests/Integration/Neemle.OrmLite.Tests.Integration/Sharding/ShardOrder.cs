namespace Neemle.OrmLite.Tests.Integration.Sharding;

// ORML-133: the one entity the sharding tests spread over several SQLite files. Customer is the routing key (a long),
// Id the caller-assigned Guid key; the table is created by the sharded migration, not by the generated baseline
// (Managed = false).
[Table("shard_orders", Managed = false)]
public sealed class ShardOrder
{
    [Key] public Guid Id { get; set; }

    public long Customer { get; set; }

    public string Note { get; set; } = "";

    public int? Qty { get; set; }
}
