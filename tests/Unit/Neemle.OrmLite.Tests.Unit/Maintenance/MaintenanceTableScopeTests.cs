using System.Data;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// ORML-364, ORML-365, ORML-366: the table-scope guard of ANALYZE and REINDEX in the core, on the journalled doubles.
public sealed class MaintenanceTableScopeTests
{
    private static Rig Scoping(Func<Journal, ScriptedProvider>? provider = null) =>
        Rig.Of(provider ?? (j => new ScriptedProvider(j) { Scopes = true }));

    private static ReindexRequest Reindex(string name) => new() { Table = Fixtures.Table(name) };

    [Fact(DisplayName = "a table-scope REINDEX opens the guard, runs the REINDEX inside it and commits: one event")]
    public async Task Reindex_table_scope_is_guarded()
    {
        var rig = Scoping();

        await rig.Maintenance.ReindexAsync(Reindex("a"));

        Assert.Equal(
            [
                "gate", "open:ops", "scope a", "execute:reindex a", "commit", "close", "dispose-connection",
                "gate-release",
            ],
            rig.Journal.Entries);
        var statement = Assert.Single(rig.Sink.Statements);
        Assert.Equal("reindex a", statement.Text);
        Assert.Equal(MaintenanceOperation.Reindex, statement.Operation);
        Assert.True(Assert.Single(rig.Ops.Transactions).Committed);
    }

    [Fact(DisplayName = "a failed guard of a table-scope REINDEX is the same instance: no REINDEX, no event, " +
        "rolled back")]
    public async Task Reindex_guard_failure()
    {
        var failure = new InvalidOperationException("no such table");
        var rig = Scoping(j => new ScriptedProvider(j) { Scopes = true, ScopeFailure = failure });

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => rig.Maintenance.ReindexAsync(Reindex("a")));

        Assert.Same(failure, thrown);
        Assert.Empty(rig.Executed);
        Assert.Empty(rig.Sink.Statements);
        Assert.False(Assert.Single(rig.Ops.Transactions).Committed);
        Assert.Equal(1, rig.Journal.Count("gate-release"));
    }

    [Fact(DisplayName = "REINDEX of an index, REINDEX of the database and ANALYZE of the database open no guard")]
    public async Task Other_scopes_have_no_guard()
    {
        var rig = Scoping();

        await rig.Maintenance.ReindexAsync(new ReindexRequest { Index = Fixtures.Index("ix") });
        await rig.Maintenance.ReindexAsync();
        await rig.Maintenance.AnalyzeAsync();

        Assert.Equal(["execute:reindex ix", "execute:reindex *", "execute:analyze *"], rig.Executed);
        Assert.Equal(0, rig.Journal.Entries.Count(e => e.StartsWith("scope", StringComparison.Ordinal)));
        Assert.Empty(rig.Ops.Transactions);
        Assert.Equal(3, rig.Sink.Statements.Count);
    }

    [Fact(DisplayName = "a token cancelled once the guard has begun sends no command: the transaction is rolled back")]
    public async Task Cancelled_after_the_guard_sends_nothing()
    {
        using var cts = new CancellationTokenSource();
        var rig = Scoping(j => new ScriptedProvider(j) { Scopes = true, CancelAfterScope = cts });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => rig.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Fixtures.Table("a") }, cts.Token));

        Assert.Empty(rig.Executed);
        Assert.Empty(rig.Sink.Statements);
        var transaction = Assert.Single(rig.Ops.Transactions);
        Assert.False(transaction.Committed);
        Assert.True(transaction.RolledBack);
        Assert.Equal(1, rig.Journal.Count("gate-release"));
    }

    [Fact(DisplayName = "a failing command propagates as the same instance and its guard transaction is rolled back")]
    public async Task Command_failure_rolls_the_guard_back()
    {
        var failure = new InvalidOperationException("boom");
        var rig = Scoping();
        rig.Ops.FailureByText["analyze a"] = failure;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => rig.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Fixtures.Table("a") }));

        Assert.Same(failure, thrown);
        var transaction = Assert.Single(rig.Ops.Transactions);
        Assert.False(transaction.Committed);
        Assert.True(transaction.RolledBack);
        Assert.True(transaction.IsDisposed);
        Assert.Equal(["execute:analyze a"], rig.Executed);
    }

    [Fact(DisplayName = "a token cancelled after the command ran still commits, with a commit that ignores the token")]
    public async Task Commit_ignores_the_callers_token()
    {
        using var cts = new CancellationTokenSource();
        var rig = Scoping();
        rig.Ops.Answer = () =>
        {
            cts.Cancel();
            return new DataTableReader(new DataTable());
        };

        await rig.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Fixtures.Table("a") }, cts.Token);

        var transaction = Assert.Single(rig.Ops.Transactions);
        Assert.True(transaction.Committed);
        Assert.False(transaction.CommitToken.CanBeCanceled);
        Assert.Equal("analyze a", Assert.Single(rig.Sink.Statements).Text);
    }
}
