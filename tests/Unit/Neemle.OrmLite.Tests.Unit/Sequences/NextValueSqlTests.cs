using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Sequences;

public sealed class NextValueSqlTests
{
    private const string Single =
        "SELECT pg_catalog.nextval(c.oid) FROM pg_catalog.pg_class c WHERE c.oid = "
        + "pg_catalog.to_regclass(pg_catalog.quote_ident( @p0 )) AND c.relkind = 'S'";

    private const string Batch =
        "SELECT pg_catalog.nextval(c.oid) FROM pg_catalog.pg_class c CROSS JOIN pg_catalog.generate_series(1, @p0 ) "
        + "AS g(n) WHERE c.oid = pg_catalog.to_regclass(pg_catalog.quote_ident( @p1 )) AND c.relkind = 'S' ORDER BY g.n";

    private static DataTable Rows(params long[] values)
    {
        var table = new DataTable();
        table.Columns.Add("nextval", typeof(long));
        foreach (var value in values) table.Rows.Add(value);
        return table;
    }

    [Fact(DisplayName = "ORML-608 a single draw is one PostgreSQL statement that resolves the sequence by catalogue")]
    public async Task A_single_draw()
    {
        var store = new StatementDatabase();
        store.Answer(Rows(41));
        await using var context = store.Context(PostgresProvider.Instance);

        var value = await context.NextValueAsync("Order Nos");

        Assert.Equal(41, value);
        var seen = Assert.Single(store.Commands);
        Assert.Equal(Single, seen.Text);
        Assert.Equal("Order Nos", Assert.Single(seen.Values).Value);
        Assert.Null(seen.Transaction);
    }

    [Fact(DisplayName = "ORML-608 a batch is one PostgreSQL statement ordered by the series, in the order it was read")]
    public async Task A_batch_draw()
    {
        var store = new StatementDatabase();
        store.Answer(Rows(-10, -15, -20));
        await using var context = store.Context(PostgresProvider.Instance);

        var values = await context.NextValuesAsync("s", 3);

        Assert.Equal(new[] { -10L, -15L, -20L }, values);
        var seen = Assert.Single(store.Commands);
        Assert.Equal(Batch, seen.Text);
        Assert.Equal(3, seen.Values["p0"]);
        Assert.Equal("s", seen.Values["p1"]);
    }

    [Fact(DisplayName = "ORML-608 a unit of work draws on its own connection and transaction")]
    public async Task A_unit_draw()
    {
        var store = new StatementDatabase();
        store.Answer(Rows(1)).Answer(Rows(2, 3));
        await using var context = store.Context(PostgresProvider.Instance);
        await using var unit = await UnitOfWork.BeginAsync(context);

        var one = await unit.NextValueAsync("s");
        var two = await unit.NextValuesAsync("s", 2);

        Assert.Equal(1, one);
        Assert.Equal(new[] { 2L, 3L }, two);
        Assert.Equal(1, store.Opened);
        Assert.All(store.Commands, seen => Assert.NotNull(seen.Transaction));
    }

    [Theory(DisplayName = "ORML-608 no row means the sequence is unknown, by name")]
    [InlineData(1)]
    [InlineData(2)]
    public async Task No_row_is_an_unknown_sequence(int count)
    {
        var store = new StatementDatabase();
        store.Answer(Rows());
        await using var context = store.Context(PostgresProvider.Instance);

        var refusal = await Assert.ThrowsAsync<UnknownSequenceException>(() => context.NextValuesAsync("nope", count));

        Assert.Equal(("postgres", "nope"), (refusal.Provider, refusal.Name));
    }

    [Fact(DisplayName = "ORML-608 SQLSTATE 2200H is the exhausted sequence, and any other error stays the driver's")]
    public async Task Exhaustion_is_named()
    {
        var store = new StatementDatabase();
        var other = new StateError("42501");
        store.Answer(new StateError("2200H")).Answer(other);
        await using var context = store.Context(PostgresProvider.Instance);

        var exhausted = await Assert.ThrowsAsync<SequenceExhaustedException>(() => context.NextValueAsync("s"));
        var passed = await Assert.ThrowsAsync<StateError>(() => context.NextValueAsync("s"));

        Assert.Equal(("postgres", "s"), (exhausted.Provider, exhausted.Name));
        Assert.Same(other, passed);
    }

    private sealed class StateError(string state) : DbException
    {
        public override string SqlState => state;
    }
}
