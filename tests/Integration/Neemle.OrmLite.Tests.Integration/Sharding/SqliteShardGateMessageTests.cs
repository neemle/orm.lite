// Reviewer test (ORML-133, section 803 FULL, round 1), placed as proposed.
namespace Neemle.OrmLite.Tests.Integration.Sharding;

// ORML-133 AC-133-06 / docs/sharding.md "Refusals": what a caller may log about a sharded file names no path. The
// most likely operational failure of a sharded table is a wait on one file's single-writer gate.
public sealed class SqliteShardGateMessageTests
{
    [Fact(DisplayName = "a call that cannot get a shard file's writer gate fails without naming the file")]
    public async Task Gate_wait_names_no_file()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.InitializedAsync();

        // Another unit of work holds slot 0's writer gate (the gate is keyed by the file), so the sharded call waits
        // out the provider's busy timeout and fails.
        await using var holder = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = h.PathOf(0) });
        await using var unit = await UnitOfWork.BeginAsync(holder);

        var failure = await Assert.ThrowsAnyAsync<Exception>(
            () => table.InsertAsync(ShardHarness.Order(0, "blocked")));

        Assert.DoesNotContain("orders-0.db", failure.Message);
        Assert.DoesNotContain("shard-it-", failure.Message);
    }
}
