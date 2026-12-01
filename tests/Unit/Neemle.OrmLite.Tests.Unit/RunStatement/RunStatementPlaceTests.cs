using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

/// <summary>
/// ORML-290 AC3 on doubles: inside a unit of work every statement runs on the unit's own connection and transaction
/// and opens no other; on a context each runs on a connection of its own, outside any transaction; the token reaches
/// the command, and a cancelled one runs nothing. A write on a context from ForReads is refused before a connection.
/// </summary>
public sealed class RunStatementPlaceTests
{
    private static readonly Func<IStatementTarget, Task>[] Everything =
    [
        t => t.ExecuteAsync(StatementTrees.Delete()),
        t => t.ExecuteAsync(StatementCompiler.Compile(StatementTrees.Delete(), PostgresProvider.Instance, StatementKind.Write)),
        t => t.ScalarAsync<long>(StatementTrees.Count()),
        t => t.ScalarAsync<long>(StatementCompiler.Compile(StatementTrees.Count(), PostgresProvider.Instance, StatementKind.Read)),
        t => t.RowsAsync(StatementTrees.DeleteReturning(), r => r.GetGuid(0)),
        t => t.RowsAsync(StatementCompiler.Compile(StatementTrees.Select(), PostgresProvider.Instance, StatementKind.Read), StatementItem.Map),
    ];

    public static TheoryData<int> Calls => [0, 1, 2, 3, 4, 5];

    [Theory(DisplayName = "ORML-290 AC3 in a unit of work every member and form runs on the unit's connection and transaction and opens no second connection")]
    [MemberData(nameof(Calls))]
    public async Task A_unit_runs_on_its_own_connection_and_transaction(int call)
    {
        await using var open = await OpenTarget.OpenAsync("unit");
        var unit = open.Unit!;
        var connection = (StatementConnection)unit.Connection;
        var opened = open.Store.Opened;

        await Everything[call](open.Target);

        var seen = Assert.Single(open.Store.Commands);
        Assert.Equal(connection.Id, seen.Connection);
        Assert.Same(unit.Transaction, seen.Transaction);
        Assert.Equal(opened, open.Store.Opened);
        Assert.Equal(1, open.Store.Begun);
    }

    [Theory(DisplayName = "ORML-290 AC3 on a context every member and form runs on a connection of its own and outside a transaction")]
    [MemberData(nameof(Calls))]
    public async Task A_context_runs_on_its_own_connection(int call)
    {
        await using var open = await OpenTarget.OpenAsync("context");

        await Everything[call](open.Target);

        var seen = Assert.Single(open.Store.Commands);
        Assert.Null(seen.Transaction);
        Assert.Equal(1, open.Store.Opened);
        Assert.Equal(0, open.Store.Begun);
    }

    [Theory(DisplayName = "ORML-290 AC3 the token reaches the command through every member and form")]
    [MemberData(nameof(Calls))]
    public async Task The_token_reaches_the_command(int call)
    {
        foreach (var where in new[] { "context", "unit" })
        {
            await using var open = await OpenTarget.OpenAsync(where);
            using var source = new CancellationTokenSource();
            var token = source.Token;

            await (call switch
            {
                0 => (Task)open.Target.ExecuteAsync(StatementTrees.Delete(), token),
                1 => open.Target.ExecuteAsync(StatementCompiler.Compile(StatementTrees.Delete(), open.Provider, StatementKind.Write), token),
                2 => (Task)open.Target.ScalarAsync<long>(StatementTrees.Count(), token),
                3 => open.Target.ScalarAsync<long>(StatementCompiler.Compile(StatementTrees.Count(), open.Provider, StatementKind.Read), token),
                4 => (Task)open.Target.RowsAsync(StatementTrees.DeleteReturning(), r => r.GetGuid(0), token),
                _ => open.Target.RowsAsync(StatementCompiler.Compile(StatementTrees.Select(), open.Provider, StatementKind.Read), StatementItem.Map, token),
            });

            Assert.Equal(token, Assert.Single(open.Store.Commands).Token);
        }
    }

    [Theory(DisplayName = "ORML-290 AC3 a cancelled token raises OperationCanceledException through every member and form and runs nothing")]
    [MemberData(nameof(Calls))]
    public async Task A_cancelled_token_runs_nothing(int call)
    {
        foreach (var where in new[] { "context", "unit" })
        {
            await using var open = await OpenTarget.OpenAsync(where);
            using var source = new CancellationTokenSource();
            await source.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call switch
            {
                0 => (Task)open.Target.ExecuteAsync(StatementTrees.Delete(), source.Token),
                1 => open.Target.ExecuteAsync(StatementCompiler.Compile(StatementTrees.Delete(), open.Provider, StatementKind.Write), source.Token),
                2 => (Task)open.Target.ScalarAsync<long>(StatementTrees.Count(), source.Token),
                3 => open.Target.ScalarAsync<long>(StatementCompiler.Compile(StatementTrees.Count(), open.Provider, StatementKind.Read), source.Token),
                4 => (Task)open.Target.RowsAsync(StatementTrees.DeleteReturning(), r => r.GetGuid(0), source.Token),
                _ => open.Target.RowsAsync(StatementCompiler.Compile(StatementTrees.Select(), open.Provider, StatementKind.Read), StatementItem.Map, source.Token),
            });

            Assert.Empty(open.Store.Commands);
        }
    }

    [Fact(DisplayName = "ORML-290 AC3 a unit that saw a cancelled statement is still usable, and disposing it without a commit rolls it back")]
    public async Task A_unit_survives_a_cancelled_statement_and_rolls_back()
    {
        var store = new StatementDatabase();
        await using var context = store.Context();
        await using (var unit = await UnitOfWork.BeginAsync(context))
        {
            using var source = new CancellationTokenSource();
            await source.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unit.ExecuteAsync(StatementTrees.Delete(), source.Token));

            Assert.Equal(1, await unit.ExecuteAsync(StatementTrees.Delete()));
            Assert.Single(store.Commands);
        }

        Assert.Equal(0, store.Committed);
    }

    [Fact(DisplayName = "ORML-290 AC3 a statement that runs in a unit and then commits is committed once and refused after")]
    public async Task A_committed_unit_ran_its_statements()
    {
        var store = new StatementDatabase();
        await using var context = store.Context();
        await using var unit = await UnitOfWork.BeginAsync(context);

        await unit.ExecuteAsync(StatementTrees.Delete());
        await unit.CommitAsync();

        Assert.Equal(1, store.Committed);
        Assert.Single(store.Commands);
        Sync.Throws<InvalidOperationException>(() => unit.ExecuteAsync(StatementTrees.Delete()));
    }

    [Fact(DisplayName = "ORML-290 AC3 a context runs a statement compiled for its own provider and refuses one compiled for another")]
    public async Task A_context_runs_the_statement_of_its_own_provider()
    {
        var store = new StatementDatabase();
        await using var context = store.Context(Sqlite.SqliteProvider.Instance);

        var sqlite = StatementCompiler.Compile(StatementTrees.Delete(), Sqlite.SqliteProvider.Instance, StatementKind.Write);
        var postgres = StatementCompiler.Compile(StatementTrees.Delete(), PostgresProvider.Instance, StatementKind.Write);

        Sync.Throws<ArgumentException>(() => context.ExecuteAsync(postgres));
        Assert.Equal(1, await context.ExecuteAsync(sqlite));
    }

    private static readonly Func<OrmContext, Func<Task>>[] OnReplica =
    [
        c => () => c.ExecuteAsync(StatementTrees.Delete()),
        c => () => c.ExecuteAsync(StatementCompiler.Compile(StatementTrees.Delete(), c.Provider, StatementKind.Write)),
        c => () => c.ScalarAsync<Guid>(StatementTrees.DeleteReturning()),
        c => () => c.ScalarAsync<Guid>(StatementCompiler.Compile(StatementTrees.DeleteReturning(), c.Provider, StatementKind.Write)),
        c => () => c.RowsAsync(StatementTrees.DeleteReturning(), r => r.GetGuid(0)),
        c => () => c.RowsAsync(StatementCompiler.Compile(StatementTrees.DeleteReturning(), c.Provider, StatementKind.Write), r => r.GetGuid(0)),
    ];

    public static TheoryData<int> ReplicaCalls => [0, 1, 2, 3, 4, 5];

    [Theory(DisplayName = "ORML-290 AC3 a write on a context from ForReads is refused through every member and form, before a connection, and the read runs on the replica")]
    [MemberData(nameof(ReplicaCalls))]
    public async Task A_write_on_a_replica_context_is_refused(int call)
    {
        ProviderRegistry.Register(ReplicaFactory.Instance);
        var replica = new StatementDatabase();
        var primaryBefore = ReplicaFactory.Instance.Primary.Commands.Count;
        await using var primary = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = ReplicaFactory.ProviderId,
            ReplicaDataSource = replica.Source(),
        });
        var reads = primary.ForReads();

        var refusal = Sync.Throws<InvalidOperationException>(OnReplica[call](reads));

        Assert.Contains("needs the primary database", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(replica.Commands);
        Assert.Equal(0, replica.Opened);

        await reads.RowsAsync(StatementTrees.Select(), StatementItem.Map);
        await reads.ScalarAsync<long>(StatementTrees.Count());
        Assert.Equal(2, replica.Commands.Count);
        Assert.Equal(primaryBefore, ReplicaFactory.Instance.Primary.Commands.Count);
    }

    [Fact(DisplayName = "ORML-290 AC4 the replica refusal comes before the capability check of the compile")]
    public async Task The_replica_refusal_comes_before_the_capability_check()
    {
        ProviderRegistry.Register(LimitedReplicaFactory.Instance);
        var replica = new StatementDatabase();
        await using var primary = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = LimitedReplicaFactory.ProviderId,
            ReplicaDataSource = replica.Source(),
        });

        var refusal = Sync.Throws<InvalidOperationException>(() => primary.ForReads().ExecuteAsync(StatementTrees.InsertReturning()));

        Assert.Contains("needs the primary database", refusal.Message, StringComparison.Ordinal);
        Sync.Throws<CapabilityNotSupportedException>(() => primary.ExecuteAsync(StatementTrees.InsertReturning()));
    }

    private sealed class LimitedReplicaFactory : IProviderFactory
    {
        public const string ProviderId = "unit-limited-replica";

        public static readonly LimitedReplicaFactory Instance = new();

        public string Id => ProviderId;

        public ISqlProvider CreateProvider(OrmLiteOptions options) => new LimitedProvider(Capability.Returning);

        public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) => new DriverSource("Host=primary");

        public DbDataSource? CreateReplicaDataSource(OrmLiteOptions options) => options.ReplicaDataSource;
    }
}
