using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// ORML-155: a table-scope ANALYZE first runs the provider's table probe, un-evented, on the same gate entry and
// connection; the port's default and every provider that does not override it run the ANALYZE alone.
public sealed class MaintenanceTableProbeTests
{
    private static AnalyzeRequest Table(string name, TimeSpan? timeout = null) =>
        new() { Table = Fixtures.Table(name), Timeout = timeout };

    private static Rig Probing() => Rig.Of(j => new ScriptedProvider(j) { Probes = true });

    [Fact(DisplayName = "a table-scope ANALYZE runs the probe then the ANALYZE on one gate entry and one connection, and reports exactly one event, the ANALYZE")]
    public async Task Probe_then_analyze_one_event()
    {
        var rig = Probing();

        await rig.Maintenance.AnalyzeAsync(Table("a"));

        Assert.Equal(1, rig.Journal.Count("probe-render"));
        Assert.Equal(
            ["gate", "open:ops", "execute:probe a", "execute:analyze a", "close", "dispose-connection", "gate-release"],
            rig.Journal.Entries.Where(e => e != "probe-render"));
        Assert.Single(rig.Ops.Connections);
        var statement = Assert.Single(rig.Sink.Statements);
        Assert.Equal("analyze a", statement.Text);
        Assert.Equal(MaintenanceOperation.Analyze, statement.Operation);
        Assert.Equal(StatementKind.Maintenance, statement.Kind);
    }

    [Fact(DisplayName = "a failed probe propagates as the same instance, the ANALYZE is never sent, nothing is reported and everything is released")]
    public async Task Probe_failure()
    {
        var failure = new InvalidOperationException("no such table");
        var rig = Probing();
        rig.Ops.FailureByText["probe a"] = failure;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Maintenance.AnalyzeAsync(Table("a")));

        Assert.Same(failure, thrown);
        Assert.Equal(["probe a"], rig.Executed.Select(e => e["execute:".Length..]));
        Assert.Empty(rig.Sink.Statements);
        Assert.All(rig.Ops.Commands, c => Assert.True(c.IsDisposed));
        Assert.True(rig.Ops.Connections[0].IsDisposed);
        Assert.Equal(1, rig.Journal.Count("gate"));
        Assert.Equal(1, rig.Journal.Count("gate-release"));
    }

    [Fact(DisplayName = "a database-scope ANALYZE renders and runs no probe")]
    public async Task Database_scope_has_no_probe()
    {
        var rig = Probing();

        await rig.Maintenance.AnalyzeAsync();

        Assert.Equal(0, rig.Journal.Count("probe-render"));
        Assert.Equal(["gate", "open:ops", "execute:analyze *", "close", "dispose-connection", "gate-release"], rig.Journal.Entries);
        Assert.Single(rig.Sink.Statements);
    }

    [Fact(DisplayName = "a provider that renders no probe (the port's default) runs the ANALYZE alone")]
    public async Task Null_probe_runs_analyze_only()
    {
        var rig = Rig.Of();

        await rig.Maintenance.AnalyzeAsync(Table("a"));

        Assert.Equal(1, rig.Journal.Count("probe-render"));
        Assert.Equal(["execute:analyze a"], rig.Executed);
        Assert.Equal("analyze a", Assert.Single(rig.Sink.Statements).Text);
    }

    [Fact(DisplayName = "the caller's token and the request's timeout reach the probe command as well as the ANALYZE")]
    public async Task Token_and_timeout_reach_the_probe()
    {
        var rig = Probing();
        using var cts = new CancellationTokenSource();

        await rig.Maintenance.AnalyzeAsync(Table("a", TimeSpan.FromMilliseconds(1200)), cts.Token);

        Assert.Equal(2, rig.Ops.Commands.Count);
        Assert.All(rig.Ops.Commands, c => Assert.Equal(2, c.CommandTimeout));
        Assert.All(rig.Ops.Commands, c => Assert.Equal(cts.Token, c.ExecuteToken));
    }

    [Fact(DisplayName = "without a timeout the probe leaves CommandTimeout to the driver")]
    public async Task No_timeout_on_the_probe()
    {
        var rig = Probing();

        await rig.Maintenance.AnalyzeAsync(Table("a"));

        Assert.Equal(2, rig.Ops.Commands.Count);
        Assert.All(rig.Ops.Commands, c => Assert.False(c.TimeoutSet));
    }

    [Fact(DisplayName = "the port's default and PostgreSQL render no probe")]
    public void Default_and_postgres_render_no_probe()
    {
        IMaintenanceProvider bare = new BarePort();
        IMaintenanceProvider postgres = PostgresProvider.Instance;

        Assert.Null(bare.RenderTableProbe(Fixtures.Table("notes")));
        Assert.Null(postgres.RenderTableProbe(Fixtures.Table("notes")));
    }

    [Fact(DisplayName = "SQLite renders the probe as a SELECT of the one quoted table, and names the table as its ANALYZE does")]
    public void Sqlite_probe_render()
    {
        IMaintenanceProvider sqlite = SqliteProvider.Instance;

        Assert.Equal("SELECT 1 FROM main.\"notes\" LIMIT 0", sqlite.RenderTableProbe(Fixtures.Table("notes")));
        Assert.Equal("SELECT 1 FROM main.\"no\"\"tes\" LIMIT 0", sqlite.RenderTableProbe(Fixtures.Table("no\"tes")));
        foreach (var name in new[] { "notes", "no\"tes", "a b", "ünï" })
        {
            var table = Fixtures.Table(name);
            var probe = sqlite.RenderTableProbe(table)!;
            var analyze = sqlite.RenderAnalyze(table);
            Assert.Equal(analyze["ANALYZE ".Length..], probe["SELECT 1 FROM ".Length..^" LIMIT 0".Length]);
        }
    }
}
