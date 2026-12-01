using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Which of a contribution's two declarations of what the migration does runs: Nodes, which a consumer has always been able
// to replace, or the Plan that came with the options. Whichever is assigned last decides, and the runner never mixes them.
public sealed class MigrationPlanPrecedenceTests
{
    private static readonly Node[] Replaced = [new RawSql(null, "SELECT 'replaced'")];

    private static MigrationContribution Declaring() =>
        MigrationContribution.For<MigrationOptionsTests.Declared>("0100_declares", Reversibility.Reversible, overridesDown: false);

    [Fact(DisplayName = "assigning Nodes to a generated contribution drops its Plan, so the options it came with are not applied to the replaced operations")]
    public void Assigning_nodes_drops_the_plan()
    {
        var replaced = Declaring() with { Nodes = _ => Replaced };

        Assert.Null(replaced.Plan);
        Assert.Same(Replaced, replaced.Nodes!(Postgres.PostgresProvider.Instance));
    }

    [Fact(DisplayName = "assigning the Plan after the Nodes keeps the Plan")]
    public void Assigning_the_plan_after_the_nodes_keeps_it()
    {
        var chosen = Declaring() with
        {
            Nodes = _ => Replaced,
            Plan = _ => (Replaced, new MigrationOptions(TimeSpan.FromSeconds(2))),
        };

        Assert.NotNull(chosen.Plan);
        Assert.Equal(TimeSpan.FromSeconds(2), chosen.Plan!(Postgres.PostgresProvider.Instance).Options.LockTimeout);
    }

    [Fact(DisplayName = "a contribution whose Nodes were replaced runs the replacement and asks nothing of its unit, even on a provider that cannot honour options")]
    public async Task A_replaced_nodes_run_without_the_options()
    {
        var log = new UnitLog();
        await using var source = new UnitSource(log);
        var provider = new SpyProvider(log, Support.None);

        await MigrationRunner.RunAsync(source, provider, [Declaring() with { Nodes = _ => Replaced }]);

        Assert.Contains(log.Commands, command => command.Text == "SELECT 'replaced'");
        Assert.DoesNotContain(log.Commands, command => command.Text.Contains("\"things\"", StringComparison.Ordinal));
        Assert.Empty(provider.Handed);
    }

    [Fact(DisplayName = "a contribution whose Plan was assigned after its Nodes runs the Plan's operations with the Plan's options")]
    public async Task A_plan_assigned_last_runs_with_its_options()
    {
        var log = new UnitLog();
        await using var source = new UnitSource(log);
        var provider = new SpyProvider(log, Support.Native);
        var options = new MigrationOptions(TimeSpan.FromSeconds(2));

        await MigrationRunner.RunAsync(source, provider, [
            Declaring() with { Nodes = _ => [new RawSql(null, "SELECT 'ignored'")], Plan = _ => (Replaced, options) },
        ]);

        Assert.Contains(log.Commands, command => command.Text == "SELECT 'replaced'");
        Assert.DoesNotContain(log.Commands, command => command.Text == "SELECT 'ignored'");
        Assert.Equal(options, Assert.Single(provider.Handed));
    }
}
