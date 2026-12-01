// §803 FULL proposal (ORML-276, FULL, round 1); placed unchanged.
using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class MigrationTimeoutAttackTests
{
    [Fact]
    public void L1_Previous_four_parameter_Of_signature_still_exists()
    {
        var method = typeof(MigrationContribution).GetMethod(
            nameof(MigrationContribution.Of),
            BindingFlags.Public | BindingFlags.Static,
            binder: null,
            types:
            [
                typeof(string),
                typeof(Reversibility),
                typeof(IReadOnlyList<Node>),
                typeof(Action<MigrationBuilder>)
            ],
            modifiers: null);

        Assert.NotNull(method);
        Assert.Equal(typeof(MigrationContribution), method!.ReturnType);
    }

    [Fact]
    public async Task L2_Speed_Up_is_evaluated_once_per_pending_migration()
    {
        await RunCountedAsync();

        Assert.Equal(1, CountedMigration.UpCalls);
    }

    [Fact]
    public async Task L2_Size_Options_do_not_construct_a_second_node_graph()
    {
        await RunCountedAsync();

        // Count actual user-created nodes, avoiding GC/timing thresholds.
        Assert.Equal(CountedMigration.NodeCount, CountedMigration.NodesConstructed);
    }

    private static async Task RunCountedAsync()
    {
        CountedMigration.UpCalls = 0;
        CountedMigration.NodesConstructed = 0;

        var log = new UnitLog();
        await using var source = new UnitSource(log);
        var provider = new SpyProvider(log, Support.Native);
        var migration = MigrationContribution.For<CountedMigration>(
            "0100_counted", Reversibility.Irreversible, overridesDown: false);

        await MigrationRunner.RunAsync(source, provider, [migration]);

        Assert.Equal(
            CountedMigration.NodeCount,
            log.Commands.Count(command => command.Text == "SELECT 1"));
    }

    public sealed class CountedMigration : Migration
    {
        public const int NodeCount = 256;
        public static int UpCalls;
        public static int NodesConstructed;

        public override void Up(MigrationBuilder builder)
        {
            UpCalls++;
            for (var i = 0; i < NodeCount; i++)
            {
                builder.Add(new RawSql(null, "SELECT 1"));
                NodesConstructed++;
            }
        }
    }

    [Fact]
    public async Task L4_Postgres_setup_commands_receive_statement_timeout()
    {
        var log = new UnitLog();
        await using var source = new UnitSource(log);
        var migration = MigrationContribution.Of(
            "0100_setup",
            Reversibility.Irreversible,
            [new RawSql(null, "SELECT 1")],
            options: new MigrationOptions(
                LockTimeout: TimeSpan.FromSeconds(20),
                StatementTimeout: TimeSpan.FromSeconds(1)));

        await MigrationRunner.RunAsync(
            source, PostgresProvider.Instance, [migration]);

        var settings = log.Commands
            .Where(command => command.Text == "SELECT set_config(@n, @v, true)")
            .ToList();

        Assert.Equal(2, settings.Count);
        Assert.All(settings, command => Assert.Equal(1, command.Timeout));
    }
}
