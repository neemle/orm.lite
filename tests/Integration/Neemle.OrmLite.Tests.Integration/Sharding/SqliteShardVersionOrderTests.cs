// Written for ORML-133, section 803 FULL, round 1 (finding F1): the reviewer's held test over-specified the refusal, so
// these two prove the promise of ShardMigrationPlan.Then itself.
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Sharding;

// ORML-133 AC-133-03: the order the caller writes the versions in is the order they are applied (that is what
// ShardMigrationPlan.Then promises), and a file that holds the versions written first is never called foreign.
// The plan below is written v1, v2, v10; ordinal name order is v1, v10, v2, and v10 needs the column v2 adds.
public sealed class SqliteShardVersionOrderTests
{
    private static ShardMigrationPlan Added() => ShardHarness.Baseline().Then("v2",
        new AddColumn("shard_orders", new ColumnDef("shipped", new TypeRef(ColumnType.Int32))));

    private static ShardMigrationPlan Indexed() => Added().Then("v10",
        new CreateIndex("ix_shard_orders_shipped", "shard_orders", NodeList.Create([new ColumnRef("shipped")])));

    [Fact(DisplayName
        = "versions are applied in the order they are written: v10 after v2, on every file, and a rerun changes nothing")]
    public async Task Written_order_is_applied()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.OpenAsync();

        var report = await table.MigrateAsync(Indexed());
        var again = await table.MigrateAsync(Indexed());

        Assert.True(report.Complete);
        Assert.All(again.Slots, s => Assert.Equal(ShardSlotOutcome.AlreadyCurrent, s.Outcome));
        for (var slot = 0; slot < h.Slots; slot++)
        {
            Assert.Equal(["v1", "v10", "v2"], ShardOracle.Versions(h.PathOf(slot)));
            Assert.Contains("shipped", ShardOracle.Columns(h.PathOf(slot)));
            Assert.Contains("ix_shard_orders_shipped", ShardOracle.Indexes(h.PathOf(slot)));
        }
    }

    [Fact(DisplayName = "files that hold v1 and v2 accept the plan when it gains a version named v10")]
    public async Task A_later_version_does_not_make_the_files_foreign()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.OpenAsync();
        await table.MigrateAsync(Added());

        var report = await table.MigrateAsync(Indexed());

        Assert.True(report.Complete);
        Assert.All(report.Slots, s => Assert.Equal(ShardSlotOutcome.Applied, s.Outcome));
        for (var slot = 0; slot < h.Slots; slot++)
        {
            Assert.Equal(["v1", "v10", "v2"], ShardOracle.Versions(h.PathOf(slot)));
            Assert.Contains("ix_shard_orders_shipped", ShardOracle.Indexes(h.PathOf(slot)));
        }
    }
}
