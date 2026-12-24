using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class RunLockWaitTests
{
    private static void AssertWaitsInShortTransactions(OnlineDriver driver)
    {
        var wait = driver.Lines[0];
        Assert.StartsWith("[30] do $$", wait, StringComparison.Ordinal);
        Assert.Contains("set local lock_timeout = '100ms'", wait, StringComparison.Ordinal);
        Assert.Contains("perform pg_catalog.pg_advisory_lock(727274); exit;", wait, StringComparison.Ordinal);
        Assert.Contains("commit; end loop;", wait, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a PostgreSQL run waits for the run lock in short transactions")]
    public async Task A_run_waits_in_short_transactions()
    {
        var driver = new OnlineDriver();

        await MigrationRunner.RunAsync(driver, PostgresProvider.Instance, []);

        AssertWaitsInShortTransactions(driver);
    }

    [Fact(DisplayName = "a PostgreSQL revert waits for the run lock in short transactions")]
    public async Task A_revert_waits_in_short_transactions()
    {
        var driver = new OnlineDriver();
        driver.Applied.Add("0100_a");
        var contribution = MigrationContribution.Of(
            "0100_a", Reversibility.Reversible, [new RawSql(null, "SELECT 1")], down: b => b.Raw("postgres", "SELECT 2"));

        await MigrationRunner.RevertAsync(driver, PostgresProvider.Instance, contribution);

        AssertWaitsInShortTransactions(driver);
    }
}
