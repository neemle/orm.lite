using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class OnlineUnitTests
{
    private static readonly CreateIndex Online = new("ix_online", "t", [new ColumnRef("c")]) { Concurrently = true };

    private static readonly Node Sql = new RawSql(null, "SELECT 1");

    private static MigrationContribution Plain() =>
        MigrationContribution.Of("0100_sql", Reversibility.Irreversible, [new RawSql(null, "SELECT 2")]);

    private static IReadOnlyList<Node> Shape(string name) =>
        name switch
        {
            "mixed" => [Online, Sql],
            "two" => [Online, Online with { Index = "ix_second" }],
            "nested" => [new Script([Online])],
            _ => [new ReconcileIndex(Online, [new ColumnRef("c")])],
        };

    private static async Task<Exception> Refused(OnlineDriver driver, OnlineProvider provider, MigrationContribution online)
    {
        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(driver, provider, [Plain(), online]));

        Assert.NotNull(refusal);
        Assert.Contains("'ix_online'", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(driver.Lines, line => line.Contains("SELECT 2", StringComparison.Ordinal));
        Assert.DoesNotContain(driver.Lines, line => line.Contains("INSERT INTO", StringComparison.Ordinal));
        Assert.DoesNotContain(driver.Lines, line => line.StartsWith("PLAN", StringComparison.Ordinal));
        return refusal;
    }

    [Theory(DisplayName = "a run refuses a concurrent index that is not alone at the top of its unit, before any pending statement")]
    [InlineData("mixed", "move it to a migration that does nothing else", typeof(InvalidOperationException))]
    [InlineData("two", "move it to a migration that does nothing else", typeof(InvalidOperationException))]
    [InlineData("nested", "add it to the migration as an operation of its own", typeof(InvalidOperationException))]
    [InlineData("reconcile", "drop Concurrently", typeof(ArgumentException))]
    public async Task Unit_shape(string shape, string remedy, Type kind)
    {
        var driver = new OnlineDriver();
        var online = MigrationContribution.Of("0200_ix", Reversibility.Irreversible, Shape(shape));

        var refusal = await Refused(driver, new OnlineProvider(driver), online);

        Assert.IsType(kind, refusal);
        Assert.Contains(remedy, refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a run refuses a concurrent index in a migration that declares a timeout")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Timeouts(bool locks)
    {
        var driver = new OnlineDriver();
        var limit = TimeSpan.FromSeconds(1);
        var options = locks ? new MigrationOptions(LockTimeout: limit) : new MigrationOptions(StatementTimeout: limit);
        var online = MigrationContribution.Of("0200_ix", Reversibility.Reversible, [Online], options);

        var refusal = await Refused(driver, new OnlineProvider(driver), online);

        Assert.Contains("remove them from this migration", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a run refuses a concurrent index from a provider whose run plan is not exclusive")]
    public async Task Run_plan()
    {
        var driver = new OnlineDriver();
        var online = MigrationContribution.Of("0200_ix", Reversibility.Reversible, [Online]);

        var refusal = await Refused(driver, new OnlineProvider(driver) { Exclusive = false }, online);

        Assert.Contains("run plan is not exclusive", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ApplyAsync refuses the same shapes before any command reaches the driver")]
    public async Task ApplyAsync_refuses()
    {
        var driver = new OnlineDriver();

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MigrationRunner.ApplyAsync(driver, new OnlineProvider(driver), Shape("mixed")));

        Assert.Contains("'ix_online'", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(driver.Lines);
    }

    [Fact(DisplayName = "a revert whose Down mixes a concurrent index is refused before any command reaches the driver")]
    public async Task RevertAsync_refuses()
    {
        var driver = new OnlineDriver();
        var contribution = MigrationContribution.Of(
            "0200_ix", Reversibility.Reversible, [new DropIndex("ix_online")],
            down: b => b.CreateIndexConcurrently("ix_online", "t", "c").DropIndex("ix_other"));

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MigrationRunner.RevertAsync(driver, new OnlineProvider(driver), contribution));

        Assert.Contains("move it to a migration that does nothing else", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(driver.Lines);
    }

    [Fact(DisplayName = "a lone concurrent index runs outside a transaction and a unit without one passes unchanged")]
    public async Task Allowed_units()
    {
        var driver = new OnlineDriver();
        var online = MigrationContribution.Of("0200_ix", Reversibility.Reversible, [Online]);

        await MigrationRunner.RunAsync(driver, new OnlineProvider(driver), [online]);

        Assert.Contains("PLAN 0200_ix", driver.Lines);
        Assert.DoesNotContain("BEGIN", driver.Lines);
        Assert.Null(OnlineUnit.Refusal(
            [new CreateIndex("ix", "t", [new ColumnRef("c")]), Sql],
            new MigrationOptions(LockTimeout: TimeSpan.FromSeconds(1)),
            null));
    }
}
