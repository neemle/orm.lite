// Reviewer test (ORML-133, section 803 FULL, round 1), placed as proposed.
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Sharding;

// ORML-133 AC-133-02/03: the plan builds the physical table the two-key addressing depends on, so it must declare the
// table the binding maps and the keys it addresses rows by. This plan has the mapped column names (so the name-only
// schema check of ShardedTable passes) and no key at all.
public sealed class SqliteShardPlanKeysTests
{
    private static ShardMigrationPlan Unkeyed() => new ShardMigrationPlan("shard_orders",
    [
        MigrationContribution.Of("v1", Reversibility.Irreversible, [new CreateTable("shard_orders", NodeList.Create(
        [
            new ColumnDef("id", new TypeRef(ColumnType.Uuid), true, false),
            new ColumnDef("customer", new TypeRef(ColumnType.Int64), true, false),
            new ColumnDef("note", new TypeRef(ColumnType.Text), true, false),
            new ColumnDef("qty", new TypeRef(ColumnType.Int32), true, false),
        ]))]),
    ]);

    [Fact(DisplayName
        = "a baseline that does not declare the keys the binding addresses rows by is refused before any file is " +
            "created")]
    public async Task Baseline_declares_the_bound_keys()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.OpenAsync();

        var refusal = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.MigrateAsync(Unkeyed()));

        Assert.Equal(ShardingRefusalKind.InvalidMigrationPlan, refusal.Kind);
        Assert.Empty(Directory.GetFileSystemEntries(h.Directory));
    }
}
