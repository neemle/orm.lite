using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

/// <summary>
/// ORML-290 AC3 and AC7 on doubles: a write that runs outside a unit of work enters the provider's writer gate exactly
/// once, whichever member runs it (the gate serialises writers on SQLite), releases it, and passes the token to it;
/// a read and a statement inside a unit never enter it, because the unit holds it.
/// </summary>
public sealed class RunStatementWriterGateTests
{
    private static async Task<(GateProvider Provider, StatementDatabase Store, OrmContext Context)> OpenAsync()
    {
        var store = new StatementDatabase();
        var provider = new GateProvider();
        return (provider, store, store.Context(provider));
    }

    // The Node form only: this provider is not one of the library's own, so a Statement it compiles is not runnable on it
    // (ORML-378) and the Statement form has no gate to enter here (see A_statement_of_a_provider_of_a_caller_never_reaches_the_gate);
    // the Statement form of the library's own SQLite provider is driven through the gate by
    // A_library_statement_write_on_a_sqlite_context_waits_for_the_writer_gate.
    private static readonly Func<OrmContext, ISqlProvider, CancellationToken, Task>[] Writes =
    [
        (c, _, t) => c.ExecuteAsync(StatementTrees.Delete(), t),
        (c, _, t) => c.ScalarAsync<Guid>(StatementTrees.DeleteReturning(), t),
        (c, _, t) => c.RowsAsync(StatementTrees.DeleteReturning(), r => r.GetGuid(0), t),
    ];

    public static TheoryData<int> WriteCalls => [0, 1, 2];

    [Theory(DisplayName = "ORML-290 AC7 a write through Execute, Scalar and Rows on a context enters the writer gate once, releases it and passes the token")]
    [MemberData(nameof(WriteCalls))]
    public async Task A_write_enters_the_gate_once(int call)
    {
        var (provider, store, context) = await OpenAsync();
        await using var owned = context;
        store.Answer(StatementTrees.Id).Answer(FakeDatabase.Rows([("id", StatementTrees.Id)]));
        using var source = new CancellationTokenSource();

        await Writes[call](context, provider, source.Token);

        Assert.Equal([source.Token], provider.Entered);
        Assert.Equal(1, provider.Released);
        Assert.Single(store.Commands);
    }

    private static readonly Func<OrmContext, ISqlProvider, Task>[] Reads =
    [
        (c, _) => c.ScalarAsync<long>(StatementTrees.Count()),
        (c, _) => c.RowsAsync(StatementTrees.Select(), StatementItem.Map),
    ];

    public static TheoryData<int> ReadCalls => [0, 1];

    [Theory(DisplayName = "ORML-290 AC7 a read never enters the writer gate")]
    [MemberData(nameof(ReadCalls))]
    public async Task A_read_does_not_enter_the_gate(int call)
    {
        var (provider, store, context) = await OpenAsync();
        await using var owned = context;

        await Reads[call](context, provider);

        Assert.Empty(provider.Entered);
        Assert.Single(store.Commands);
    }

    [Theory(DisplayName = "ORML-290 AC7 nothing run in a unit of work enters the gate: the unit holds it")]
    [MemberData(nameof(WriteCalls))]
    public async Task A_unit_never_enters_the_gate(int call)
    {
        var (provider, store, context) = await OpenAsync();
        await using var owned = context;
        store.Answer(StatementTrees.Id).Answer(FakeDatabase.Rows([("id", StatementTrees.Id)]));
        await using var unit = await UnitOfWork.BeginAsync(context);

        _ = call switch
        {
            0 => await unit.ExecuteAsync(StatementTrees.Delete()),
            1 => (await unit.ScalarAsync<Guid>(StatementTrees.DeleteReturning())).GetHashCode(),
            _ => (await unit.RowsAsync(StatementTrees.DeleteReturning(), r => r.GetGuid(0))).Count,
        };

        Assert.Empty(provider.Entered);
        Assert.Single(store.Commands);
    }

    [Fact(DisplayName = "ORML-378 a Statement a provider of a caller compiled never reaches the writer gate, a context or a unit: it is refused before it")]
    public async Task A_statement_of_a_provider_of_a_caller_never_reaches_the_gate()
    {
        var (provider, store, context) = await OpenAsync();
        await using var owned = context;
        await using var unit = await UnitOfWork.BeginAsync(context);
        var write = StatementCompiler.Compile(StatementTrees.DeleteReturning(), provider, StatementKind.Write);
        var read = StatementCompiler.Compile(StatementTrees.Count(), provider, StatementKind.Read);

        Sync.Throws<ArgumentException>(() => context.ExecuteAsync(write));
        Sync.Throws<ArgumentException>(() => context.ScalarAsync<Guid>(write));
        Sync.Throws<ArgumentException>(() => context.RowsAsync(write, r => r.GetGuid(0)));
        Sync.Throws<ArgumentException>(() => context.ScalarAsync<long>(read));
        Sync.Throws<ArgumentException>(() => unit.ExecuteAsync(write));
        Sync.Throws<ArgumentException>(() => unit.RowsAsync(read, StatementItem.Map));

        Assert.Empty(provider.Entered);
        Assert.Empty(store.Commands);
    }

    [Theory(DisplayName = "ORML-290 AC7 a Statement the library compiled for SQLite waits for the writer gate through Execute, Scalar and Rows, and sends no command until it is released")]
    [MemberData(nameof(WriteCalls))]
    public async Task A_library_statement_write_on_a_sqlite_context_waits_for_the_writer_gate(int call)
    {
        var store = new StatementDatabase();
        await using var context = store.Context(SqliteProvider.Instance);
        store.Answer(StatementTrees.Id).Answer(FakeDatabase.Rows([("id", StatementTrees.Id)]));
        var statement = StatementCompiler.Compile(StatementTrees.DeleteReturning(), SqliteProvider.Instance, StatementKind.Write);
        var held = await SqliteProvider.Instance.EnterWriteAsync(store.Source());

        Task run = call switch
        {
            0 => context.ExecuteAsync(statement),
            1 => context.ScalarAsync<Guid>(statement),
            _ => context.RowsAsync(statement, r => r.GetGuid(0)),
        };
        await Task.Delay(300);

        Assert.False(run.IsCompleted, "the statement ran while the writer gate was held");
        Assert.Empty(store.Commands);
        await held!.DisposeAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(store.Commands);
    }

    /// <summary>PostgreSQL as it renders, with a writer gate that counts how it is entered and released.</summary>
    private sealed class GateProvider : ISqlProvider
    {
        private readonly ISqlProvider _inner = PostgresProvider.Instance;
        private int _held;

        public List<CancellationToken> Entered { get; } = [];

        public int Released { get; private set; }

        public string Id => _inner.Id;

        public CapabilitySet Capabilities => _inner.Capabilities;

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public ValueTask<IAsyncDisposable?> EnterWriteAsync(DbDataSource source, CancellationToken ct = default)
        {
            Entered.Add(ct);
            _held++;
            return ValueTask.FromResult<IAsyncDisposable?>(new Lease(this));
        }

        private sealed class Lease(GateProvider owner) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                owner._held--;
                owner.Released++;
                return ValueTask.CompletedTask;
            }
        }
    }
}
