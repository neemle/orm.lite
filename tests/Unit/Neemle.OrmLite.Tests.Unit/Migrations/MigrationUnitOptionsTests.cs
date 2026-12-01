using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// The runner and the PostgreSQL hook against a driver double: what reaches the driver, in which order, and under which
// command timeout. Real engines are the Integration tier's.
public sealed class MigrationUnitOptionsTests
{
    private static readonly Node[] Statement = [new RawSql(null, "SELECT 1")];

    private static MigrationContribution Plain(string version) =>
        MigrationContribution.Of(version, Reversibility.Irreversible, Statement);

    private static MigrationContribution Declaring(
        string version, TimeSpan? wait = null, TimeSpan? run = null, Action<MigrationBuilder>? down = null) =>
        MigrationContribution.Of(
            version, Reversibility.Reversible, Statement, new MigrationOptions(wait, run), down);

    private static Task RunAsync(ISqlProvider provider, UnitLog log, params MigrationContribution[] all) =>
        MigrationRunner.RunAsync(new UnitSource(log), provider, all);

    [Fact(DisplayName = "a unit with options begins through the provider hook with exactly its options, and the units around it begin the ordinary way")]
    public async Task Options_reach_only_their_own_unit()
    {
        var log = new UnitLog();
        var provider = new SpyProvider(log, Support.Native);
        var options = new MigrationOptions(TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(1500));

        await RunAsync(provider, log, Plain("0100_a"), Declaring("0200_b", options.LockTimeout, options.StatementTimeout), Plain("0300_c"));

        Assert.Equal([options], provider.Handed);
        var begins = log.Lines.Select((line, at) => (line, at)).Where(p => p.line is "BEGIN" or "HOOK").Select(p => p.line).ToList();
        Assert.Equal(["BEGIN", "HOOK", "BEGIN", "BEGIN"], begins);
        Assert.Equal(3, log.Lines.Count(line => line == "COMMIT"));
    }

    [Fact(DisplayName = "the statement timeout is the command timeout, in whole seconds rounded up, of every command of that unit and of no other unit")]
    public async Task Statement_timeout_is_the_command_timeout_of_its_unit_only()
    {
        var log = new UnitLog();
        var provider = new SpyProvider(log, Support.Native);

        await RunAsync(
            provider, log,
            Plain("0100_a"),
            Declaring("0200_b", run: TimeSpan.FromMilliseconds(1500)),
            Declaring("0300_c", wait: TimeSpan.FromSeconds(9)),
            Plain("0400_d"));

        var unit = log.UnitOf("0200_b");
        Assert.NotEmpty(unit);
        Assert.All(unit, command => Assert.Equal(2, command.Timeout));
        Assert.Contains(unit, c => c.Text == "SELECT 1");
        foreach (var other in new[] { "0100_a", "0300_c", "0400_d" })
            Assert.All(log.UnitOf(other), command => Assert.Equal(0, command.Timeout));
    }

    [Fact(DisplayName = "a provider that states no support refuses a declaring migration by name before any transaction begins, and still runs one without options")]
    public async Task A_provider_without_the_capability_refuses_before_any_unit()
    {
        var log = new UnitLog();
        var provider = new SpyProvider(log, Support.None);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => RunAsync(
            provider, log, Plain("0100_a"), Declaring("0200_b", wait: TimeSpan.FromSeconds(1))));

        Assert.Equal(Capability.MigrationTimeouts, refusal.Capability);
        Assert.Contains("0200_b", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("MigrationTimeouts", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("BEGIN", log.Lines);
        Assert.Empty(provider.Handed);

        await RunAsync(provider, log, Plain("0100_a"));

        Assert.Contains("COMMIT", log.Lines);
    }

    [Fact(DisplayName = "an emulated capability is honoured: the unit begins through the hook")]
    public async Task Emulated_is_honoured()
    {
        var log = new UnitLog();
        var provider = new SpyProvider(log, Support.Emulated);

        await RunAsync(provider, log, Declaring("0100_a", wait: TimeSpan.FromSeconds(1)));

        Assert.Single(provider.Handed);
    }

    [Fact(DisplayName = "options that cannot be held are refused by name with the migration's version before any unit of the run executes")]
    public async Task Invalid_options_are_refused_before_any_unit()
    {
        var log = new UnitLog();
        var provider = new SpyProvider(log, Support.Native);
        var corrupt = new MigrationContribution("0200_b", Reversibility.Irreversible, _ => ["SELECT 1"], null)
        {
            Plan = _ => (Statement, new MigrationOptions(StatementTimeout: TimeSpan.Zero)),
        };

        var refusal = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => RunAsync(provider, log, Plain("0100_a"), corrupt));

        Assert.Equal("StatementTimeout", refusal.ParamName);
        Assert.Contains("migration 0200_b", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("BEGIN", log.Lines);
        Assert.DoesNotContain(log.Commands, c => c.Text.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a provider that states a level and does not implement the hook refuses by name from the default member")]
    public async Task The_default_hook_refuses_by_name()
    {
        var log = new UnitLog();

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => RunAsync(
            new HooklessProvider(), log, Declaring("0100_a", wait: TimeSpan.FromSeconds(1))));

        Assert.Equal(Capability.MigrationTimeouts, refusal.Capability);
        Assert.Contains("MigrationOptions", refusal.Node, StringComparison.Ordinal);
        Assert.DoesNotContain(log.Commands, c => c.Text.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a Down the author wrote declares its own options, which are the ones its revert unit begins with")]
    public async Task A_written_down_declares_its_own_options()
    {
        var log = new UnitLog();
        log.Applied.Add("0100_a");
        var provider = new SpyProvider(log, Support.Native);
        var contribution = Declaring(
            "0100_a", wait: TimeSpan.FromSeconds(9),
            down: b => b.StatementTimeout(TimeSpan.FromSeconds(3)).DropTable("things"));

        await MigrationRunner.RevertAsync(new UnitSource(log), provider, contribution);

        Assert.Equal([new MigrationOptions(StatementTimeout: TimeSpan.FromSeconds(3))], provider.Handed);
        Assert.All(log.UnitOf("0100_a").Where(c => c.Text.StartsWith("DROP TABLE", StringComparison.Ordinal)), c => Assert.Equal(3, c.Timeout));
    }

    [Fact(DisplayName = "a Down derived from an Up inverts it under the Up's options, and a revert without options begins the ordinary way")]
    public async Task A_derived_down_takes_the_options_of_its_up()
    {
        var log = new UnitLog();
        log.Applied.Add("0100_declares");
        var provider = new SpyProvider(log, Support.Native);
        var contribution = MigrationContribution.For<MigrationOptionsTests.Declared>("0100_declares", Reversibility.Reversible, overridesDown: false);

        await MigrationRunner.RevertAsync(new UnitSource(log), provider, contribution);

        Assert.Equal([new MigrationOptions(TimeSpan.FromSeconds(4), TimeSpan.FromMilliseconds(1500))], provider.Handed);
        Assert.Contains(log.Commands, c => c.Text.StartsWith("DROP TABLE", StringComparison.Ordinal) && c.Timeout == 2);

        var plainLog = new UnitLog();
        plainLog.Applied.Add("0100_a");
        var plain = new SpyProvider(plainLog, Support.Native);
        await MigrationRunner.RevertAsync(new UnitSource(plainLog), plain, Declaring("0100_a", down: b => b.DropTable("things")) with { Plan = null });
        Assert.Empty(plain.Handed);
    }

    [Fact(DisplayName = "a revert of a contribution that declares options is refused by the capability check before any connection work, as a run is")]
    public async Task A_revert_checks_the_capability()
    {
        var log = new UnitLog();
        log.Applied.Add("0100_a");
        var provider = new SpyProvider(log, Support.None);

        await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => MigrationRunner.RevertAsync(
            new UnitSource(log), provider, Declaring("0100_a", down: b => b.LockTimeout(TimeSpan.FromSeconds(1)).DropTable("things"))));

        Assert.DoesNotContain("BEGIN", log.Lines);
    }

    [Fact(DisplayName = "on PostgreSQL both options become transaction-local settings in milliseconds, set inside the unit before its first statement")]
    public async Task Postgres_sets_both_settings_inside_the_unit()
    {
        var log = new UnitLog();

        await RunAsync(PostgresProvider.Instance, log, Declaring("0100_a", TimeSpan.FromMilliseconds(2500), TimeSpan.FromMilliseconds(1500)));

        var settings = log.Commands.Where(c => c.Text == "SELECT set_config(@n, @v, true)").ToList();
        Assert.Equal(2, settings.Count);
        Assert.Equal(new object?[] { "lock_timeout", "2500ms" }, settings[0].Values);
        Assert.Equal(new object?[] { "statement_timeout", "1500ms" }, settings[1].Values);
        Assert.Equal(settings[0].Transaction, log.Commands.Single(c => c.Text == "SELECT 1").Transaction);
        var order = log.Lines;
        Assert.True(order.IndexOf("BEGIN") < order.FindIndex(l => l.Contains("set_config(@n", StringComparison.Ordinal)));
        Assert.True(order.FindIndex(l => l.Contains("set_config(@n", StringComparison.Ordinal)) < order.FindIndex(l => l.EndsWith("SELECT 1", StringComparison.Ordinal)));
        // The limits start when the settings are installed, but the commands that install them are bounded by the statement
        // timeout as well: 1500 ms is 2 whole seconds for the driver.
        Assert.All(settings, c => Assert.Equal(2, c.Timeout));
    }

    [Fact(DisplayName = "on PostgreSQL a unit that declares one option sets only that one, and a unit that declares none sets nothing")]
    public async Task Postgres_sets_only_what_is_declared()
    {
        var log = new UnitLog();

        await RunAsync(PostgresProvider.Instance, log, Declaring("0100_a", wait: TimeSpan.FromSeconds(2)), Plain("0200_b"), Declaring("0300_c", run: TimeSpan.FromSeconds(1)));

        var settings = log.Commands.Where(c => c.Text == "SELECT set_config(@n, @v, true)").Select(c => c.Values).ToList();
        Assert.Equal(
            new[] { new object?[] { "lock_timeout", "2000ms" }, new object?[] { "statement_timeout", "1000ms" } },
            settings.Select(values => values.ToArray()));
        Assert.Equal(0, log.UnitOf("0200_b").Count(c => c.Text.Contains("set_config(@n", StringComparison.Ordinal)));
    }

    [Fact(DisplayName = "on PostgreSQL a failing setting rolls the unit back, runs none of its statements and records no version")]
    public async Task A_failing_setting_rolls_back()
    {
        var failure = new InvalidOperationException("setting refused");
        var log = new UnitLog().FailOn("set_config(@n", failure);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RunAsync(PostgresProvider.Instance, log, Declaring("0100_a", wait: TimeSpan.FromSeconds(2))));

        Assert.Same(failure, error);
        Assert.Contains("ROLLBACK", log.Lines);
        Assert.DoesNotContain("COMMIT", log.Lines);
        Assert.DoesNotContain(log.Commands, c => c.Text == "SELECT 1");
        Assert.DoesNotContain(log.Commands, c => c.Text.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a statement over its limit fails the unit: it is rolled back and no version is recorded")]
    public async Task A_failing_statement_rolls_back_the_unit()
    {
        var timeout = new InvalidOperationException("canceling statement due to statement timeout");
        var log = new UnitLog().FailOn("SELECT 1", timeout);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RunAsync(PostgresProvider.Instance, log, Declaring("0100_a", run: TimeSpan.FromSeconds(1))));

        Assert.Same(timeout, error);
        Assert.Contains("ROLLBACK", log.Lines);
        Assert.DoesNotContain(log.Commands, c => c.Text.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "ApplyAsync runs its operations in a unit that begins the ordinary way, with no options and no history row")]
    public async Task ApplyAsync_declares_nothing()
    {
        var log = new UnitLog();
        var provider = new SpyProvider(log, Support.Native);

        await MigrationRunner.ApplyAsync(new UnitSource(log), provider, Statement);

        Assert.Empty(provider.Handed);
        Assert.Contains(log.Commands, c => c.Text == "SELECT 1" && c.Timeout == 0);
        Assert.Equal(["BEGIN", "COMMIT"], log.Lines.Where(line => line is "BEGIN" or "COMMIT" or "HOOK"));
        Assert.DoesNotContain(log.Commands, c => c.Text.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a migration with no Down whose operations have no inverse is refused when it is reverted, before any connection work")]
    public async Task A_revert_with_no_inverse_is_refused()
    {
        var log = new UnitLog();
        var provider = new SpyProvider(log, Support.Native);

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MigrationRunner.RevertAsync(new UnitSource(log), provider, Plain("0100_a") with { Reversibility = Reversibility.Reversible }));

        Assert.Contains("none can be derived", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(log.Lines);
    }
}
