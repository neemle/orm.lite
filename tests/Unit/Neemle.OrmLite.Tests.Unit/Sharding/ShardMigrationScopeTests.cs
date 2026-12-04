// Reviewer test (ORML-133, section 803 FULL, round 1), placed as proposed.
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Sharding;

// ORML-133 AC-133-03: the plan changes the table of the table the caller bound. The binding maps shard_rows; this plan
// is self-consistent about another table, so today it runs over every slot and reports Applied.
// The class shares the one registered double of ShardFixtures, so it never runs beside the other ShardFake tests.
[Collection("ShardFake")]
public sealed class ShardMigrationScopeTests
{
    private static async Task<(ShardedTable<ShardRow> Table, ShardFixtures.Journal Journal)> OpenAsync(int n = 2)
    {
        var (_, journal, _) = ShardFixtures.Reset();
        return (await OrmLite.OpenShardedAsync(ShardFixtures.Layout(n), ShardFixtures.Binding()), journal);
    }

    [Fact(DisplayName = "a plan whose table is not the table the binding maps is refused before any slot is asked")]
    public async Task Plan_table_is_the_bound_table()
    {
        var (table, journal) = await OpenAsync();
        var plan = new ShardMigrationPlan("shard_roes",
        [
            MigrationContribution.Of("v1", Reversibility.Irreversible, [new CreateTable("shard_roes",
                NodeList.Create([new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)]))]),
        ]);

        var refusal = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.MigrateAsync(plan));

        Assert.Equal(ShardingRefusalKind.InvalidMigrationPlan, refusal.Kind);
        Assert.DoesNotContain(journal.Calls, c => c.StartsWith("inspect") || c.StartsWith("create"));
    }
}
