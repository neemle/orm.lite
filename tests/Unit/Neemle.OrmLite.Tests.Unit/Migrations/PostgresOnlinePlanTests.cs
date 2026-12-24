using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class PostgresOnlinePlanTests
{
    private const string Build = "CREATE INDEX CONCURRENTLY IF NOT EXISTS \"ix\" ON \"t\" (\"c\")";

    private static readonly CreateIndex Online = new("ix", "t", [new ColumnRef("c")]) { Concurrently = true };

    private static object?[]? State(string name) =>
        name switch
        {
            "absent" => ["r", false, null, null, null],
            "valid" => ["r", true, true, "t", true],
            "invalid" => ["r", true, false, "t", true],
            "elsewhere" => ["r", true, true, "other", false],
            "not-an-index" => ["r", true, null, null, null],
            "partitioned" => ["p", false, null, null, null],
            _ => null,
        };

    private static IOnlineMigrationPlanner Planner() =>
        Assert.IsAssignableFrom<IOnlineMigrationPlanner>(PostgresProvider.Instance.Planner);

    private static async Task<(OnlinePlan? Plan, Exception? Refusal, OnlineDriver Driver)> Plan(string state)
    {
        var driver = new OnlineDriver();
        driver.Catalog.Enqueue(State(state));
        await using var connection = await driver.OpenConnectionAsync();
        OnlinePlan? plan = null;
        var refusal = await Record.ExceptionAsync(
            async () => plan = await Planner().PlanOnlineAsync(connection, Online, null, CancellationToken.None));
        Assert.DoesNotContain(driver.Lines, line => line.Contains("DROP", StringComparison.Ordinal));
        Assert.Single(driver.Lines);
        return (plan, refusal, driver);
    }

    [Theory(DisplayName = "an index that is not there, or a table that is not there, plans the concurrent build alone")]
    [InlineData("absent")]
    [InlineData("no-table")]
    public async Task Absent(string state)
    {
        var (plan, refusal, _) = await Plan(state);

        Assert.Null(refusal);
        var statement = Assert.Single(plan!.Statements);
        Assert.Equal(Build, statement.Text);
    }

    [Fact(DisplayName = "a valid index of that name on that table is adopted with no statement")]
    public async Task Valid_is_adopted()
    {
        var (plan, refusal, _) = await Plan("valid");

        Assert.Null(refusal);
        Assert.Empty(plan!.Statements);
    }

    [Theory(DisplayName = "an invalid index, another table's index, another relation and a partitioned parent are refused by name")]
    [InlineData("invalid", "drop it (DROP INDEX CONCURRENTLY \"ix\")")]
    [InlineData("elsewhere", "is on table 'other'")]
    [InlineData("not-an-index", "a relation that is not an index has that name")]
    [InlineData("partitioned", "table 't' is partitioned")]
    public async Task Refusals(string state, string words)
    {
        var (plan, refusal, _) = await Plan(state);

        Assert.Null(plan);
        var named = Assert.IsType<ArgumentException>(refusal);
        Assert.Contains("'ix'", named.Message, StringComparison.Ordinal);
        Assert.Contains("'t'", named.Message, StringComparison.Ordinal);
        Assert.Contains(words, named.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "verify passes a valid index of that table and refuses a missing, invalid or foreign one")]
    [InlineData("valid", null)]
    [InlineData("absent", "does not exist after its build")]
    [InlineData("no-table", "does not exist after its build")]
    [InlineData("invalid", "is not valid")]
    [InlineData("elsewhere", "is on table 'other'")]
    public async Task Verify(string state, string? words)
    {
        var driver = new OnlineDriver();
        driver.Catalog.Enqueue(State(state));
        await using var connection = await driver.OpenConnectionAsync();

        var refusal = await Record.ExceptionAsync(
            () => Planner().VerifyOnlineAsync(connection, Online, CancellationToken.None));

        if (words is null) Assert.Null(refusal);
        else Assert.Contains(words, Assert.IsType<ArgumentException>(refusal).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "only a concurrent index at the top is online")]
    public void Is_online()
    {
        var planner = Planner();

        Assert.True(planner.IsOnline(Online));
        Assert.False(planner.IsOnline(Online with { Concurrently = false }));
        Assert.False(planner.IsOnline(new RawSql(null, "SELECT 1")));
        Assert.False(planner.IsOnline(new Script([Online])));
    }

    [Fact(DisplayName = "a run builds a concurrent index on PostgreSQL with no transaction and no command timeout, verifies and records")]
    public async Task A_run_builds_verifies_and_records()
    {
        var driver = new OnlineDriver();
        driver.Catalog.Enqueue(State("absent"));
        driver.Catalog.Enqueue(State("valid"));
        var online = MigrationContribution.Of("0100_ix", Reversibility.Reversible, [Online]);

        await MigrationRunner.RunAsync(driver, PostgresProvider.Instance, [online]);

        var built = driver.Lines.IndexOf("[0] " + Build);
        var record = driver.Lines.FindIndex(line => line.Contains("INSERT INTO", StringComparison.Ordinal));
        Assert.True(built >= 0 && record > built);
        Assert.Empty(driver.Catalog);
        Assert.DoesNotContain("BEGIN", driver.Lines);
    }

    [Fact(DisplayName = "a run on a partitioned parent is refused before the build and records nothing")]
    public async Task A_run_on_a_partitioned_parent()
    {
        var driver = new OnlineDriver();
        driver.Catalog.Enqueue(State("partitioned"));
        var online = MigrationContribution.Of("0100_ix", Reversibility.Reversible, [Online]);

        await Assert.ThrowsAsync<ArgumentException>(
            () => MigrationRunner.RunAsync(driver, PostgresProvider.Instance, [online]));

        Assert.DoesNotContain("[0] " + Build, driver.Lines);
        Assert.DoesNotContain(driver.Lines, line => line.Contains("INSERT INTO", StringComparison.Ordinal));
    }
}
