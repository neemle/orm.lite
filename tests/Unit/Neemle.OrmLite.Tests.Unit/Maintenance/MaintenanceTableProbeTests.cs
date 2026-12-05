using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// ORML-155 (rewritten by ORML-364, ORML-365 and ORML-366, section 701.1, each test keeps its intent): a table-scope
// ANALYZE first opens the provider's table-scope guard, which is no event, on the same gate entry and connection, and
// runs inside the transaction it returns; the port's default and every provider that does not override it run the
// ANALYZE alone. The class keeps the name of the probe it was written for.
public sealed class MaintenanceTableProbeTests
{
    private static AnalyzeRequest Table(string name, TimeSpan? timeout = null) =>
        new() { Table = Fixtures.Table(name), Timeout = timeout };

    private static Rig Scoping() => Rig.Of(j => new ScriptedProvider(j) { Scopes = true });

    [Fact(DisplayName = "a table-scope ANALYZE opens the guard, runs the ANALYZE inside it and commits, on one " +
        "gate entry and one connection, and reports exactly one event, the ANALYZE")]
    public async Task Scope_then_analyze_one_event()
    {
        var rig = Scoping();

        await rig.Maintenance.AnalyzeAsync(Table("a"));

        Assert.Equal(
            [
                "gate", "open:ops", "scope a", "execute:analyze a", "commit", "close", "dispose-connection",
                "gate-release",
            ],
            rig.Journal.Entries);
        Assert.Single(rig.Ops.Connections);
        var transaction = Assert.Single(rig.Ops.Transactions);
        Assert.True(transaction.Committed);
        Assert.False(transaction.RolledBack);
        Assert.True(transaction.IsDisposed);
        var statement = Assert.Single(rig.Sink.Statements);
        Assert.Equal("analyze a", statement.Text);
        Assert.Equal(MaintenanceOperation.Analyze, statement.Operation);
        Assert.Equal(StatementKind.Maintenance, statement.Kind);
    }

    [Fact(DisplayName = "a failed guard propagates as the same instance, its transaction is disposed uncommitted, " +
        "the ANALYZE is never sent, nothing is reported and everything is released")]
    public async Task Scope_failure()
    {
        var failure = new InvalidOperationException("no such table");
        var rig = Rig.Of(j => new ScriptedProvider(j) { Scopes = true, ScopeFailure = failure });

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Maintenance.AnalyzeAsync(Table("a")));

        Assert.Same(failure, thrown);
        Assert.Empty(rig.Executed);
        Assert.Empty(rig.Sink.Statements);
        var transaction = Assert.Single(rig.Ops.Transactions);
        Assert.False(transaction.Committed);
        Assert.True(transaction.IsDisposed);
        Assert.True(rig.Ops.Connections[0].IsDisposed);
        Assert.Equal(1, rig.Journal.Count("gate"));
        Assert.Equal(1, rig.Journal.Count("gate-release"));
    }

    [Fact(DisplayName = "a database-scope ANALYZE opens no guard")]
    public async Task Database_scope_has_no_scope()
    {
        var rig = Scoping();

        await rig.Maintenance.AnalyzeAsync();

        Assert.Equal(["gate", "open:ops", "execute:analyze *", "close", "dispose-connection", "gate-release"], rig.Journal.Entries);
        Assert.Empty(rig.Ops.Transactions);
        Assert.Single(rig.Sink.Statements);
    }

    [Fact(DisplayName = "a provider that opens no guard (the port's default) runs the ANALYZE alone, outside any " +
        "transaction")]
    public async Task Null_scope_runs_analyze_only()
    {
        var rig = Rig.Of();

        await rig.Maintenance.AnalyzeAsync(Table("a"));

        Assert.Equal(1, rig.Journal.Count("scope a"));
        Assert.Equal(["execute:analyze a"], rig.Executed);
        Assert.DoesNotContain(rig.Journal.Entries, e => e is "commit" or "rollback" or "begin");
        Assert.Equal("analyze a", Assert.Single(rig.Sink.Statements).Text);
    }

    [Fact(DisplayName = "the caller's token and the request's timeout reach the guard as well as the ANALYZE command")]
    public async Task Token_and_timeout_reach_the_scope()
    {
        var rig = Scoping();
        using var cts = new CancellationTokenSource();

        await rig.Maintenance.AnalyzeAsync(Table("a", TimeSpan.FromMilliseconds(1200)), cts.Token);

        Assert.Equal(cts.Token, rig.Scripted.ScopeToken);
        Assert.Equal(2, rig.Scripted.ScopeTimeout);
        var command = Assert.Single(rig.Ops.Commands);
        Assert.Equal(2, command.CommandTimeout);
        Assert.Equal(cts.Token, command.ExecuteToken);
    }

    [Fact(DisplayName = "without a timeout the guard is asked for none and the command leaves CommandTimeout to " +
        "the driver")]
    public async Task No_timeout_on_the_scope()
    {
        var rig = Scoping();

        await rig.Maintenance.AnalyzeAsync(Table("a"));

        Assert.Null(rig.Scripted.ScopeTimeout);
        Assert.False(Assert.Single(rig.Ops.Commands).TimeoutSet);
    }

    [Fact(DisplayName = "the port's default and PostgreSQL open no guard")]
    public async Task Default_and_postgres_open_no_scope()
    {
        IMaintenanceProvider bare = new BarePort();
        IMaintenanceProvider postgres = PostgresProvider.Instance;
        await using var connection = new FakeSource("ops", new Journal()).CreateConnection();

        Assert.Null(await bare.BeginTableScopeAsync(connection, Fixtures.Table("notes"), null, default));
        Assert.Null(await postgres.BeginTableScopeAsync(connection, Fixtures.Table("notes"), 5, default));
    }

    [Fact(DisplayName = "SQLite's guard tests the main catalog for the one table, bound as a parameter, and names " +
        "the table as its ANALYZE does")]
    public async Task Sqlite_scope_names_the_table_as_its_analyze_does()
    {
        IMaintenanceProvider sqlite = SqliteProvider.Instance;

        foreach (var name in new[] { "notes", "no\"tes", "a b", "ünï" })
        {
            var source = new FakeSource("ops", new Journal()) { ScopeTransactions = true };
            await using var connection = await source.OpenConnectionAsync();
            var table = Fixtures.Table(name);

            await sqlite.BeginTableScopeAsync(connection, table, null, default);

            var command = Assert.Single(source.Commands);
            Assert.Equal(
                "SELECT 1 FROM main.sqlite_schema WHERE type IN ('table', 'view') "
                + "AND name = $table COLLATE NOCASE LIMIT 1",
                command.CommandText);
            var parameter = Assert.Single(((Doubles.FakeParameterCollection)command.Parameters).Items);
            Assert.Equal("$table", parameter.ParameterName);
            Assert.Equal(name, parameter.Value);
            Assert.Equal("ANALYZE main.\"" + name.Replace("\"", "\"\"") + "\"", sqlite.RenderAnalyze(table));
        }
    }
}
