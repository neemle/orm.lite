using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class OnlineUnitRunnerTests
{
    private const string FromHistory = "FROM \"schema_migrations\"";

    private const string Insert = "[30] INSERT INTO \"schema_migrations\"";

    private const string Delete = "[30] DELETE FROM \"schema_migrations\"";

    private const string Unlock = "pg_advisory_unlock";

    private static readonly Node[] Index = [new CreateIndex("ix", "t", [new ColumnRef("c")])];

    private static readonly Node[] Sql = [new RawSql(null, "SELECT 1")];

    private static readonly string[] Built = ["[0] ONLINE BUILD 1", "[0] ONLINE BUILD 2", "VERIFY"];

    private static MigrationContribution Online(string version) =>
        MigrationContribution.Of(version, Reversibility.Reversible, Index);

    private static MigrationContribution OnlineDown(string version) =>
        MigrationContribution.Of(
            version, Reversibility.Reversible, [new DropIndex("ix")], down: b => b.CreateIndex("ix", "t", "c"));

    private static List<string> AfterFirstRead(OnlineDriver driver) =>
        driver.Lines.Skip(driver.Lines.FindIndex(l => l.Contains(FromHistory, StringComparison.Ordinal)) + 1).ToList();

    private static bool IsRecord(string line) => line.StartsWith(Insert, StringComparison.Ordinal);

    [Fact(DisplayName = "an online unit opens no transaction and plans, builds with no command timeout, verifies and "
        + "then records, the history insert last")]
    public async Task An_online_unit_builds_verifies_then_records_outside_a_transaction()
    {
        var driver = new OnlineDriver();

        await MigrationRunner.RunAsync(driver, new OnlineProvider(driver), [Online("0100_ix")]);

        var unit = AfterFirstRead(driver);
        Assert.Equal(6, unit.Count);
        Assert.Equal(["PLAN 0100_ix", .. Built], unit.Take(4));
        Assert.StartsWith(Insert, unit[4], StringComparison.Ordinal);
        Assert.Contains(Unlock, unit[5], StringComparison.Ordinal);
        Assert.DoesNotContain("BEGIN", driver.Lines);
    }

    [Fact(DisplayName = "a unit beside an online one in the same run keeps its transaction and the driver's timeout")]
    public async Task A_plain_unit_of_the_same_run_is_unchanged()
    {
        var driver = new OnlineDriver();
        var plain = MigrationContribution.Of("0200_sql", Reversibility.Irreversible, Sql);

        await MigrationRunner.RunAsync(driver, new OnlineProvider(driver), [Online("0100_ix"), plain]);

        var begin = driver.Lines.IndexOf("BEGIN");
        Assert.Equal("[30] SELECT 1", driver.Lines[begin + 1]);
        Assert.StartsWith(Insert, driver.Lines[begin + 2], StringComparison.Ordinal);
        Assert.Equal("COMMIT", driver.Lines[begin + 3]);
        Assert.Single(driver.Lines, line => line == "BEGIN");
    }

    [Fact(DisplayName = "an empty online plan adopts: no statement runs, the verify runs and the version is recorded")]
    public async Task An_empty_plan_adopts()
    {
        var driver = new OnlineDriver();

        await MigrationRunner.RunAsync(driver, new OnlineProvider(driver) { Build = [] }, [Online("0100_ix")]);

        var unit = AfterFirstRead(driver);
        Assert.Equal(4, unit.Count);
        Assert.Equal(["PLAN 0100_ix", "VERIFY"], unit.Take(2));
        Assert.StartsWith(Insert, unit[2], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a failing online statement surfaces unchanged, verifies nothing and records no version")]
    public async Task A_failing_statement_records_nothing()
    {
        var failure = new InvalidOperationException("build failed");
        var driver = new OnlineDriver { Failure = ("ONLINE BUILD 1", failure) };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MigrationRunner.RunAsync(driver, new OnlineProvider(driver), [Online("0100_ix")]));

        Assert.Same(failure, error);
        Assert.DoesNotContain("VERIFY", driver.Lines);
        Assert.DoesNotContain(driver.Lines, IsRecord);
        Assert.Contains(Unlock, driver.Lines[^1], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a failing verify surfaces unchanged and records no version")]
    public async Task A_failing_verify_records_nothing()
    {
        var failure = new InvalidOperationException("not valid");
        var driver = new OnlineDriver();
        var provider = new OnlineProvider(driver) { VerifyFailure = failure };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MigrationRunner.RunAsync(driver, provider, [Online("0100_ix")]));

        Assert.Same(failure, error);
        Assert.DoesNotContain(driver.Lines, IsRecord);
        Assert.Contains(Unlock, driver.Lines[^1], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an applied online migration is skipped under the exclusive plan without being planned")]
    public async Task An_applied_migration_is_not_planned()
    {
        var driver = new OnlineDriver();
        driver.Applied.Add("0100_ix");

        await MigrationRunner.RunAsync(driver, new OnlineProvider(driver), [Online("0100_ix")]);

        var after = AfterFirstRead(driver);
        Assert.Single(after);
        Assert.Contains(Unlock, after[0], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "without a run lock an online unit reads the history outside a transaction before it plans")]
    public async Task Without_a_run_lock_the_history_is_read_again()
    {
        var driver = new OnlineDriver();

        await MigrationRunner.RunAsync(driver, new OnlineProvider(driver) { Exclusive = false }, [Online("0100_ix")]);

        var unit = driver.Lines.Skip(driver.Lines.IndexOf("COMMIT") + 1).ToList();
        Assert.Equal(6, unit.Count);
        Assert.Contains(FromHistory, unit[0], StringComparison.Ordinal);
        Assert.Equal(["PLAN 0100_ix", .. Built], unit.Skip(1).Take(4));
        Assert.StartsWith(Insert, unit[5], StringComparison.Ordinal);
        Assert.Single(driver.Lines, line => line == "BEGIN");
    }

    [Fact(DisplayName = "without a run lock a version another runner applied in between is skipped")]
    public async Task A_version_applied_by_another_runner_is_skipped()
    {
        var driver = new OnlineDriver();
        driver.OnCommit = () => driver.Applied.Add("0100_ix");

        await MigrationRunner.RunAsync(driver, new OnlineProvider(driver) { Exclusive = false }, [Online("0100_ix")]);

        Assert.DoesNotContain("PLAN 0100_ix", driver.Lines);
        Assert.DoesNotContain(driver.Lines, IsRecord);
    }

    [Fact(DisplayName = "the derived revert of an online migration drops the index inside a transaction")]
    public async Task A_derived_revert_is_transactional()
    {
        var driver = new OnlineDriver();
        driver.Applied.Add("0100_ix");

        await MigrationRunner.RevertAsync(driver, new OnlineProvider(driver), Online("0100_ix"));

        var begin = driver.Lines.IndexOf("BEGIN");
        Assert.Contains(FromHistory, driver.Lines[begin + 1], StringComparison.Ordinal);
        Assert.StartsWith("[30] DROP INDEX", driver.Lines[begin + 2], StringComparison.Ordinal);
        Assert.StartsWith(Delete, driver.Lines[begin + 3], StringComparison.Ordinal);
        Assert.Equal("COMMIT", driver.Lines[begin + 4]);
        Assert.DoesNotContain("VERIFY", driver.Lines);
    }

    [Fact(DisplayName = "a revert whose operation is online runs without a transaction and forgets the version last")]
    public async Task An_online_revert_forgets_last()
    {
        var driver = new OnlineDriver();
        driver.Applied.Add("0100_ix");

        await MigrationRunner.RevertAsync(driver, new OnlineProvider(driver), OnlineDown("0100_ix"));

        var unit = AfterFirstRead(driver);
        Assert.Equal(6, unit.Count);
        Assert.Equal(["PLAN 0100_ix", .. Built], unit.Take(4));
        Assert.StartsWith(Delete, unit[4], StringComparison.Ordinal);
        Assert.DoesNotContain("BEGIN", driver.Lines);
    }

    [Fact(DisplayName = "an online revert of a version that is not applied is refused before it is planned")]
    public async Task An_online_revert_of_an_unapplied_version_is_refused()
    {
        var driver = new OnlineDriver();

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MigrationRunner.RevertAsync(driver, new OnlineProvider(driver), OnlineDown("0100_ix")));

        Assert.Contains("0100_ix is not applied", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("PLAN 0100_ix", driver.Lines);
    }

    [Fact(DisplayName = "ApplyAsync runs an online operation with no transaction and no history row")]
    public async Task ApplyAsync_runs_online_with_no_record()
    {
        var driver = new OnlineDriver();

        await MigrationRunner.ApplyAsync(driver, new OnlineProvider(driver), Index);

        Assert.Equal(["PLAN -", .. Built], driver.Lines);
    }

    [Fact(DisplayName = "an operation the planner does not call online, and an empty unit, run in a transaction")]
    public async Task Other_units_run_in_a_transaction()
    {
        var driver = new OnlineDriver();
        var provider = new OnlineProvider(driver);

        await MigrationRunner.ApplyAsync(driver, provider, Sql);
        await MigrationRunner.ApplyAsync(driver, provider, []);

        Assert.Equal(["BEGIN", "[30] SELECT 1", "COMMIT", "BEGIN", "COMMIT"], driver.Lines);
    }
}
