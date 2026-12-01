using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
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

    private static readonly Func<OrmContext, ISqlProvider, CancellationToken, Task>[] Writes =
    [
        (c, _, t) => c.ExecuteAsync(StatementTrees.Delete(), t),
        (c, p, t) => c.ExecuteAsync(StatementCompiler.Compile(StatementTrees.Delete(), p, StatementKind.Write), t),
        (c, _, t) => c.ScalarAsync<Guid>(StatementTrees.DeleteReturning(), t),
        (c, p, t) => c.ScalarAsync<Guid>(StatementCompiler.Compile(StatementTrees.DeleteReturning(), p, StatementKind.Write), t),
        (c, _, t) => c.RowsAsync(StatementTrees.DeleteReturning(), r => r.GetGuid(0), t),
        (c, p, t) => c.RowsAsync(StatementCompiler.Compile(StatementTrees.DeleteReturning(), p, StatementKind.Write), r => r.GetGuid(0), t),
    ];

    public static TheoryData<int> WriteCalls => [0, 1, 2, 3, 4, 5];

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
        (c, p) => c.ScalarAsync<long>(StatementCompiler.Compile(StatementTrees.Count(), p, StatementKind.Read)),
        (c, _) => c.RowsAsync(StatementTrees.Select(), StatementItem.Map),
        (c, p) => c.RowsAsync(StatementCompiler.Compile(StatementTrees.Select(), p, StatementKind.Read), StatementItem.Map),
    ];

    public static TheoryData<int> ReadCalls => [0, 1, 2, 3];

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
            1 => await unit.ExecuteAsync(StatementCompiler.Compile(StatementTrees.Delete(), provider, StatementKind.Write)),
            2 => (await unit.ScalarAsync<Guid>(StatementTrees.DeleteReturning())).GetHashCode(),
            3 => (await unit.ScalarAsync<Guid>(StatementCompiler.Compile(StatementTrees.DeleteReturning(), provider, StatementKind.Write))).GetHashCode(),
            4 => (await unit.RowsAsync(StatementTrees.DeleteReturning(), r => r.GetGuid(0))).Count,
            _ => (await unit.RowsAsync(StatementCompiler.Compile(StatementTrees.DeleteReturning(), provider, StatementKind.Write), r => r.GetGuid(0))).Count,
        };

        Assert.Empty(provider.Entered);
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
