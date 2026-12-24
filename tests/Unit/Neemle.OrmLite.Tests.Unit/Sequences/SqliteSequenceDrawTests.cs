using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Sequences;

public sealed class SqliteSequenceDrawTests
{
    private static DataTable Reserved(params (long Last, long Increment)[] rows)
    {
        var table = new DataTable();
        table.Columns.Add("last", typeof(long));
        table.Columns.Add("increment", typeof(long));
        foreach (var (last, increment) in rows) table.Rows.Add(last, increment);
        return table;
    }

    private static DataTable Names(params string[] names)
    {
        var table = new DataTable();
        table.Columns.Add("name", typeof(string));
        foreach (var name in names) table.Rows.Add(name);
        return table;
    }

    [Fact(DisplayName = "ORML-612 a SQLite context draws a batch in one committed transaction of its own")]
    public async Task A_context_draw_commits_by_itself()
    {
        var store = new StatementDatabase();
        store.Answer(Reserved((20, 5)));
        await using var context = store.Context(new SqliteOverDoubles());

        var values = await context.NextValuesAsync("s", 3);

        Assert.Equal(new[] { 10L, 15L, 20L }, values);
        var seen = Assert.Single(store.Commands);
        Assert.StartsWith("UPDATE \"orm_sequences\"", seen.Text, StringComparison.Ordinal);
        Assert.NotNull(seen.Transaction);
        Assert.Equal(1, store.Committed);
    }

    [Fact(DisplayName = "ORML-612 a SQLite unit of work draws in its own transaction and the draw commits nothing")]
    public async Task A_unit_draw_is_the_callers()
    {
        var store = new StatementDatabase();
        store.Answer(Reserved((1, 1)));
        await using var context = store.Context(new SqliteOverDoubles());
        await using var unit = await UnitOfWork.BeginAsync(context);

        var value = await unit.NextValueAsync("s");

        Assert.Equal(1, value);
        Assert.NotNull(Assert.Single(store.Commands).Transaction);
        Assert.Equal(0, store.Committed);
    }

    [Theory(DisplayName = "ORML-612 no row from the SQLite draw is exhausted for a held name and unknown otherwise, "
        + "told in the same transaction, and nothing commits")]
    [InlineData(true, typeof(SequenceExhaustedException))]
    [InlineData(false, typeof(UnknownSequenceException))]
    public async Task No_row_is_told_apart(bool held, Type refused)
    {
        var store = new StatementDatabase();
        store.Answer(Reserved()).Answer(held ? Names("s") : Names());
        await using var context = store.Context(new SqliteOverDoubles());

        var refusal = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => context.NextValueAsync("s"));

        Assert.IsType(refused, refusal);
        Assert.Equal(2, store.Commands.Count);
        Assert.StartsWith("SELECT \"name\" FROM \"orm_sequences\"", store.Commands[1].Text, StringComparison.Ordinal);
        Assert.Equal("s", Assert.Single(store.Commands[1].Values).Value);
        Assert.Same(store.Commands[0].Transaction, store.Commands[1].Transaction);
        Assert.Equal(0, store.Committed);
    }

    [Fact(DisplayName = "ORML-613 a draw that the driver refuses where no sequence table exists is an unknown sequence")]
    public async Task No_table_is_an_unknown_sequence()
    {
        var store = new StatementDatabase();
        store.Answer(new DriverError()).Answer(Names());
        await using var context = store.Context(new SqliteOverDoubles());

        var refusal = await Assert.ThrowsAsync<UnknownSequenceException>(() => context.NextValueAsync("s"));

        Assert.Equal(("sqlite", "s"), (refusal.Provider, refusal.Name));
        Assert.Equal(2, store.Commands.Count);
        Assert.Equal(0, store.Committed);
    }

    [Fact(DisplayName = "ORML-613 any other driver error of a draw stays the driver's")]
    public async Task Another_error_is_the_drivers()
    {
        var error = new DriverError();
        var store = new StatementDatabase();
        store.Answer(error).Answer(Names("orm_sequences"));
        await using var context = store.Context(new SqliteOverDoubles());

        var refusal = await Assert.ThrowsAsync<DriverError>(() => context.NextValueAsync("s"));

        Assert.Same(error, refusal);
        Assert.Equal(0, store.Committed);
    }

    private sealed class DriverError : DbException;
}
