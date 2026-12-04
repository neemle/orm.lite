namespace Neemle.OrmLite.Tests.Unit.Sharding;

// ORML-133 AC-133-04 custody: releasing a unit of work's connection can fail. After a commit the change is made, so
// the failure is reported as a release failure that says it committed; after a failed operation the operation's own
// exception stays the one the caller sees and carries the release failure's type name. The slots are a double that
// hands out a unit of work over doubles; one registered double is shared, so these never run beside the others.
[Collection("ShardFake")]
public sealed class ShardCleanupTests
{
    private static readonly Guid Id = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    private static async Task<(ShardedTable<ShardRow> Table, ShardFaults.Behaviour Behaviour)> OpenAsync(
        bool failStatement, bool failRelease)
    {
        var behaviour = new ShardFaults.Behaviour { FailStatement = failStatement, FailRelease = failRelease };
        var (_, _, slots) = ShardFixtures.Reset();
        slots.Provider = ShardFaults.ProviderDouble();
        slots.Begin = (_, ct) => ShardFaults.BeginAsync(behaviour, ct);
        return (await OrmLite.OpenShardedAsync(ShardFixtures.Layout(), ShardFixtures.Binding()), behaviour);
    }

    [Fact(DisplayName = "a release that fails after a commit is a ShardCleanupException that says it committed")]
    public async Task Release_failure_after_commit_is_reported_as_committed()
    {
        var (table, behaviour) = await OpenAsync(failStatement: false, failRelease: true);

        var failure = await Assert.ThrowsAsync<ShardCleanupException>(() => table.DeleteAsync(4, Id));

        Assert.True(failure.Committed);
        Assert.IsType<ShardFaults.CleanupFailure>(failure.InnerException);
        Assert.True(behaviour.Committed);
    }

    [Fact(DisplayName
        = "a release that fails after a failed operation leaves the operation's exception, naming the release failure")]
    public async Task Release_failure_after_a_failed_operation_keeps_the_primary()
    {
        var (table, behaviour) = await OpenAsync(failStatement: true, failRelease: true);

        var failure = await Assert.ThrowsAsync<ShardFaults.DriverFailure>(() => table.DeleteAsync(4, Id));

        Assert.Equal(nameof(ShardFaults.CleanupFailure), failure.Data["orm.shard.cleanup"]);
        Assert.False(behaviour.Committed);
        Assert.Equal(1, behaviour.Released);
    }

    [Fact(DisplayName = "with a release that works, a commit returns normally and a failure carries no cleanup note")]
    public async Task Working_release_adds_nothing()
    {
        var (committed, committedBehaviour) = await OpenAsync(failStatement: false, failRelease: false);
        var (failing, failingBehaviour) = await OpenAsync(failStatement: true, failRelease: false);

        Assert.Equal(1, await committed.DeleteAsync(4, Id));
        var failure = await Assert.ThrowsAsync<ShardFaults.DriverFailure>(() => failing.DeleteAsync(4, Id));

        Assert.True(committedBehaviour.Committed);
        Assert.False(failure.Data.Contains("orm.shard.cleanup"));
        Assert.Equal(1, failingBehaviour.Released);
    }
}
