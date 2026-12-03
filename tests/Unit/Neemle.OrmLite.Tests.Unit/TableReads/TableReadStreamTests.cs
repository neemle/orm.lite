using System.Data;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.TableReads;

/// <summary>
/// ORML-291 U5 (AC2, AC11, AC12): the stream of a table by name over a database double. Creating it opens nothing; the first
/// advance leases ONE connection, reads the catalogue on it and then runs the one data command on it; a row is read per advance
/// and none ahead; the lease is returned exactly once on every ending; each enumeration plans afresh; and inside a unit of work
/// it borrows the unit's connection and transaction.
/// </summary>
public sealed class TableReadStreamTests
{
    // The id is read as the CLR type of its native type: a 64-bit integer on both providers.
    private static ScriptColumn[] ItemsOf(string engine) => [new("id", engine == "sqlite" ? "integer" : "bigint", true), new("name", "text")];

    private static DataTable Rows(params (long Id, string? Name)[] rows) =>
        TableScripts.Data([("id", typeof(long)), ("name", typeof(string))], rows.Select(r => (object?[])[r.Id, r.Name]).ToArray());

    private static readonly DataTable Three = Rows((1, "a"), (2, "b"), (3, "c"));

    private static Func<string, DataTable?> Script(string engine, DataTable data, ScriptColumn[]? columns = null) =>
        TableScripts.For(engine, "items", columns ?? ItemsOf(engine), data);

    public static TheoryData<string, string> Places => TableReadArgumentTests.Places;

    [Theory(DisplayName = "ORML-291 AC11 creating a stream opens nothing and runs nothing")]
    [MemberData(nameof(Places))]
    public async Task A_stream_is_cold(string engine, string where)
    {
        await using var open = await OpenTable.OpenAsync(engine, where, Script(engine, Three));
        var opened = open.Store.Opened;
        var commands = open.Store.Commands.Count;

        _ = open.Target.StreamTableAsync("items");
        _ = open.Target.StreamTableAsync("items", new TableReadOptions { Limit = 1 });

        Assert.Equal(opened, open.Store.Opened);
        Assert.Equal(commands, open.Store.Commands.Count);
    }

    [Theory(DisplayName = "ORML-291 AC11 AC12 the first advance leases one connection and runs the catalogue reads and then the one data command on it, in that order, and one row is read per advance")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task One_lease_one_row_per_advance(string engine)
    {
        await using var open = await OpenTable.OpenAsync(engine, "context", Script(engine, Three));
        await using var rows = open.Context.StreamTableAsync("items").GetAsyncEnumerator();

        Assert.True(await rows.MoveNextAsync());

        Assert.Equal(1, open.Store.Opened);
        Assert.Equal(1, open.Store.RowsRead);
        Assert.Equal(1L, rows.Current["id"]);
        Assert.All(open.Store.Commands, c => Assert.Equal(1, c.Connection));
        Assert.All(open.Store.Commands.SkipLast(1), c => Assert.False(TableScripts.IsData(c.Text)));
        Assert.True(TableScripts.IsData(open.Store.Commands[^1].Text));
        Assert.True(await rows.MoveNextAsync());
        Assert.Equal(2, open.Store.RowsRead);
        Assert.Equal("b", rows.Current["name"]);
        Assert.Equal(0, open.Store.Disposed);
        Assert.True(await rows.MoveNextAsync());
        Assert.False(await rows.MoveNextAsync());
        Assert.Equal(3, open.Store.RowsRead);
        Assert.Equal(1, open.Store.Disposed);
        Assert.Equal(1, open.Store.Opened);
    }

    private static async Task<QueryStreamCompletion> DrainAsync(QueryStreamEnumerator<TableRow> rows)
    {
        while (await rows.MoveNextAsync())
        {
        }
        return await rows.Completion;
    }

    [Theory(DisplayName = "ORML-291 AC11 the lease is returned exactly once at the end of the rows and on an early dispose, and a disposed stream reads no further row")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_lease_returns_at_the_end_and_on_dispose(string engine)
    {
        await using var open = await OpenTable.OpenAsync(engine, "context", Script(engine, Three));

        var finished = await DrainAsync(open.Context.StreamTableAsync("items").GetAsyncEnumerator());
        Assert.Equal(QueryStreamStopReason.Completed, finished.Reason);
        Assert.Equal(3, finished.RowsYielded);
        Assert.Equal((1, 1), (open.Store.Opened, open.Store.Disposed));

        var early = open.Context.StreamTableAsync("items").GetAsyncEnumerator();
        Assert.True(await early.MoveNextAsync());
        await early.DisposeAsync();
        await early.DisposeAsync();
        Assert.Equal((2, 2), (open.Store.Opened, open.Store.Disposed));
        Assert.False(await early.MoveNextAsync());
        Assert.Equal(4, open.Store.RowsRead);
    }

    [Theory(DisplayName = "ORML-291 AC2 AC11 a token cancelled mid-stream ends it as QueryStreamCanceledException with the lease returned once")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Cancellation(string engine)
    {
        await using var open = await OpenTable.OpenAsync(engine, "context", Script(engine, Three));
        using var cancel = new CancellationTokenSource();
        await using var rows = open.Context.StreamTableAsync("items", null, cancel.Token).GetAsyncEnumerator();
        Assert.True(await rows.MoveNextAsync());

        await cancel.CancelAsync();
        var canceled = await Assert.ThrowsAsync<QueryStreamCanceledException>(async () => await rows.MoveNextAsync());

        Assert.Equal(cancel.Token, canceled.CancellationToken);
        Assert.Equal(1, canceled.RowsYielded);
        Assert.Equal(QueryStreamStopReason.Canceled, (await rows.Completion).Reason);
        Assert.Equal((1, 1), (open.Store.Opened, open.Store.Disposed));
        Assert.Equal(1, open.Store.RowsRead);
    }

    [Theory(DisplayName = "ORML-291 AC11 a stored value the kind cannot hold fails the stream as MappingFailure with the TableReadException as the cause, and a failing data command as ProviderFailure, each with the lease returned once")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Mapping_and_provider_failures(string engine)
    {
        var columns = new[] { new ScriptColumn("n", engine == "sqlite" ? "integer" : "bigint") };
        await using var bad = await OpenTable.OpenAsync(engine, "context",
            TableScripts.For(engine, "items", columns, TableScripts.Data([("n", typeof(string))], ["SECRET"])));
        await using var mapping = bad.Context.StreamTableAsync("items").GetAsyncEnumerator();

        var mapped = await Assert.ThrowsAsync<QueryStreamException>(async () => await mapping.MoveNextAsync());

        Assert.Equal(QueryStreamError.MappingFailure, mapped.Error);
        var cause = Assert.IsType<TableReadException>(mapped.InnerException);
        Assert.Equal(TableReadError.UnreadableValue, cause.Error);
        Assert.Equal("n", cause.Column);
        Assert.DoesNotContain("SECRET", cause.Message, StringComparison.Ordinal);
        Assert.Equal((1, 1), (bad.Store.Opened, bad.Store.Disposed));

        await using var broken = await OpenTable.OpenAsync(engine, "context", Script(engine, Three));
        broken.Store.Fault = text => TableScripts.IsData(text) ? new InvalidOperationException("driver down") : null;
        await using var failing = broken.Context.StreamTableAsync("items").GetAsyncEnumerator();

        var failed = await Assert.ThrowsAsync<QueryStreamException>(async () => await failing.MoveNextAsync());

        Assert.Equal(QueryStreamError.ProviderFailure, failed.Error);
        Assert.Equal("driver down", failed.InnerException?.Message);
        Assert.Equal((1, 1), (broken.Store.Opened, broken.Store.Disposed));
    }

    [Theory(DisplayName = "ORML-291 AC3 AC11 a table the catalogue refuses fails the first advance as InvalidRequest, the cause is the TableReadException, no data command ran and the lease is returned once")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_failed_prepare_returns_the_lease(string engine)
    {
        await using var open = await OpenTable.OpenAsync(engine, "context", TableScripts.For(engine, "items", ItemsOf(engine), exists: false));
        await using var rows = open.Context.StreamTableAsync("items").GetAsyncEnumerator();

        var failure = await Assert.ThrowsAsync<QueryStreamException>(async () => await rows.MoveNextAsync());

        Assert.Equal(QueryStreamError.InvalidRequest, failure.Error);
        var wrapped = Assert.IsType<QueryStreamException>(failure.InnerException);
        var cause = Assert.IsType<TableReadException>(wrapped.InnerException);
        Assert.Equal(TableReadError.UnknownTable, cause.Error);
        Assert.DoesNotContain(open.Store.Commands, c => TableScripts.IsData(c.Text));
        Assert.Equal((1, 1), (open.Store.Opened, open.Store.Disposed));
        await Assert.ThrowsAsync<QueryStreamException>(async () => await rows.MoveNextAsync());
    }

    [Theory(DisplayName = "ORML-291 AC11 each enumeration of one stream plans afresh on its own connection: a table that changed between two enumerations is read as it is then")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Each_enumeration_plans_afresh(string engine)
    {
        await using var open = await OpenTable.OpenAsync(engine, "context", Script(engine, Three));
        var stream = open.Context.StreamTableAsync("items");

        var first = new List<string>();
        await foreach (var row in stream) first.Add(string.Join(",", row.Schema.Columns.Select(c => c.Name)) + ":" + row.Count);
        open.Store.Route = Script(engine, TableScripts.Data([("id", typeof(long)), ("name", typeof(string)), ("extra", typeof(string))], [9L, "z", "x"]),
            [.. ItemsOf(engine), new("extra", "text")]);
        var second = new List<string>();
        await foreach (var row in stream) second.Add(string.Join(",", row.Schema.Columns.Select(c => c.Name)) + ":" + row.Count);

        Assert.Equal(["id,name:2", "id,name:2", "id,name:2"], first);
        Assert.Equal(["id,name,extra:3"], second);
        Assert.Equal((2, 2), (open.Store.Opened, open.Store.Disposed));
        Assert.Equal([1, 2], open.Store.Commands.Select(c => c.Connection).Distinct());
    }

    [Fact(DisplayName = "ORML-291 AC11 inside a unit of work the stream borrows the unit's connection and transaction and opens no connection of its own")]
    public async Task A_unit_stream_borrows()
    {
        await using var open = await OpenTable.OpenAsync("postgres", "unit", Script("postgres", Three));
        var opened = open.Store.Opened;
        var before = open.Store.Commands.Count;

        var seen = new List<object?>();
        await foreach (var row in open.Unit!.StreamTableAsync("items")) seen.Add(row["id"]);

        Assert.Equal([1L, 2L, 3L], seen);
        Assert.Equal(opened, open.Store.Opened);
        var ran = open.Store.Commands.Skip(before).ToList();
        Assert.True(TableScripts.IsData(ran[^1].Text));
        Assert.All(ran, c =>
        {
            Assert.Equal(1, c.Connection);
            Assert.Same(open.Unit.Transaction, c.Transaction);
        });
        Assert.Equal(0, open.Store.Disposed);
    }

    [Fact(DisplayName = "ORML-291 AC11 a second stream on the unit's connection is ConcurrentStream while the first is active, and a unit committed under a stream makes its next advance ResourceUnavailable")]
    public async Task A_unit_connection_has_one_stream()
    {
        await using var open = await OpenTable.OpenAsync("postgres", "unit", Script("postgres", Three));
        await using var first = open.Unit!.StreamTableAsync("items").GetAsyncEnumerator();
        Assert.True(await first.MoveNextAsync());
        await using var second = open.Unit.StreamTableAsync("items").GetAsyncEnumerator();

        var refused = await Assert.ThrowsAsync<QueryStreamException>(async () => await second.MoveNextAsync());
        Assert.Equal(QueryStreamError.ConcurrentStream, refused.Error);

        await open.Unit.CommitAsync();
        var unavailable = await Assert.ThrowsAsync<QueryStreamException>(async () => await first.MoveNextAsync());
        Assert.Equal(QueryStreamError.ResourceUnavailable, unavailable.Error);
    }

    [Fact(DisplayName = "ORML-291 AC11 a stream of a context whose data source is gated for another provider is ResourceMismatch at creation")]
    public async Task A_gate_of_another_provider()
    {
        var store = new TableDatabase();
        var source = store.Source();
        await using var context = new OrmContext(new GatedDataSource(PostgresProvider.Instance, source, source, source), SqliteProvider.Instance);

        var mismatch = Assert.Throws<QueryStreamException>(() => context.StreamTableAsync("items"));

        Assert.Equal(QueryStreamError.ResourceMismatch, mismatch.Error);
        Assert.Equal(0, store.Opened);
    }
}
