using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.TableReads;

// A provider factory over two database doubles, one for the primary and one for the replica, with the PostgreSQL provider
// (rendering only): the replica a context's ForReads() reads is the second double.
internal sealed class TableFactory : IProviderFactory
{
    public const string ProviderId = "unit-table-reads";

    public static readonly TableFactory Instance = new();

    public TableDatabase Primary { get; } = new();

    public string Id => ProviderId;

    public ISqlProvider CreateProvider(OrmLiteOptions options) => PostgresProvider.Instance;

    public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) => Primary.Source();

    public DbDataSource? CreateReplicaDataSource(OrmLiteOptions options) => options.ReplicaDataSource;
}

/// <summary>
/// ORML-291 U6 (AC12, AC13): the buffered read takes one connection per call on a context and none on a unit of work, returns
/// it on every ending, looks at the token before each row, and on a context from ForReads() runs on the replica.
/// </summary>
public sealed class TableReadBufferedTests
{
    private static readonly ScriptColumn[] Items = [new("id", "bigint", true), new("name", "text")];

    private static readonly DataTable Three = TableScripts.Data([("id", typeof(long)), ("name", typeof(string))], [1L, "a"], [2L, "b"], [3L, "c"]);

    public TableReadBufferedTests() => ProviderRegistry.Register(TableFactory.Instance);

    [Theory(DisplayName = "ORML-291 AC12 one buffered call on a context takes one connection for the catalogue and the rows together and returns it; on a unit it takes none")]
    [InlineData("context")]
    [InlineData("unit")]
    public async Task One_connection_per_call(string where)
    {
        await using var open = await OpenTable.OpenAsync("postgres", where, TableScripts.Postgres(Items, Three));
        var opened = open.Store.Opened;
        var before = open.Store.Commands.Count;

        var read = await open.Target.ReadTableAsync("items");
        var again = await open.Target.ReadTableAsync("items");

        Assert.Equal(3, read.Rows.Count);
        Assert.Equal(3, again.Rows.Count);
        Assert.Equal(where == "context" ? opened + 2 : opened, open.Store.Opened);
        Assert.Equal(where == "context" ? 2 : 0, open.Store.Disposed);
        var commands = open.Store.Commands.Skip(before).ToList();
        Assert.Equal(2, commands.Count(c => TableScripts.IsData(c.Text)));
        foreach (var call in commands.Chunk(commands.Count / 2))
            Assert.Single(call.Select(c => c.Connection).Distinct());
        if (where == "unit") Assert.All(commands, c => Assert.Same(open.Unit!.Transaction, c.Transaction));
        else Assert.All(commands, c => Assert.Null(c.Transaction));
    }

    [Fact(DisplayName = "ORML-291 AC12 the connection is returned when the catalogue refuses, when the data command fails and when a value cannot be read")]
    public async Task Every_ending_returns_the_connection()
    {
        await using var absent = await OpenTable.OpenAsync("postgres", "context", TableScripts.Postgres(Items, Three, exists: false));
        await Assert.ThrowsAsync<TableReadException>(() => absent.Context.ReadTableAsync("items"));
        Assert.Equal((1, 1), (absent.Store.Opened, absent.Store.Disposed));

        await using var down = await OpenTable.OpenAsync("postgres", "context", TableScripts.Postgres(Items, Three));
        down.Store.Fault = text => TableScripts.IsData(text) ? new InvalidOperationException("driver down") : null;
        Assert.Equal("driver down", (await Assert.ThrowsAsync<InvalidOperationException>(() => down.Context.ReadTableAsync("items"))).Message);
        Assert.Equal((1, 1), (down.Store.Opened, down.Store.Disposed));

        var bad = TableScripts.Data([("id", typeof(string)), ("name", typeof(string))], ["x", "a"]);
        await using var unreadable = await OpenTable.OpenAsync("postgres", "context", TableScripts.Postgres(Items, bad));
        Assert.Equal(TableReadError.UnreadableValue, (await Assert.ThrowsAsync<TableReadException>(() => unreadable.Context.ReadTableAsync("items"))).Error);
        Assert.Equal((1, 1), (unreadable.Store.Opened, unreadable.Store.Disposed));
        Assert.Equal(4, unreadable.Store.ReadersDisposed);
    }

    [Fact(DisplayName = "ORML-291 AC12 the token is looked at before each row: a token cancelled while one row is read maps no further row and the call raises the cancellation with the connection returned")]
    public async Task The_token_is_checked_before_each_row()
    {
        await using var open = await OpenTable.OpenAsync("postgres", "context", TableScripts.Postgres(Items, Three));
        using var cancel = new CancellationTokenSource();
        open.Store.OnRow = rows =>
        {
            if (rows == 1) cancel.Cancel();
        };

        var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open.Context.ReadTableAsync("items", null, cancel.Token));

        Assert.Equal(cancel.Token, canceled.CancellationToken);
        Assert.Equal(1, open.Store.RowsRead);
        Assert.Equal((1, 1), (open.Store.Opened, open.Store.Disposed));
    }

    [Fact(DisplayName = "ORML-291 AC12 a token that is cancelled before the call runs no data command")]
    public async Task A_cancelled_token()
    {
        await using var open = await OpenTable.OpenAsync("postgres", "context", TableScripts.Postgres(Items, Three));
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open.Context.ReadTableAsync("items", null, cancel.Token));

        Assert.DoesNotContain(open.Store.Commands, c => TableScripts.IsData(c.Text));
        Assert.Equal(open.Store.Opened, open.Store.Disposed);
    }

    [Fact(DisplayName = "ORML-291 AC13 a context from ForReads() runs both forms of the read on the replica and the primary sees no command")]
    public async Task ForReads_reads_the_replica()
    {
        var replica = new TableDatabase { Route = TableScripts.Postgres(Items, Three) };
        await using var context = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = TableFactory.ProviderId, ReplicaDataSource = replica.Source() });
        var primary = TableFactory.Instance.Primary.Commands.Count;

        var read = await context.ForReads().ReadTableAsync("items");
        var streamed = 0;
        await foreach (var _ in context.ForReads().StreamTableAsync("items")) streamed++;

        Assert.Equal(3, read.Rows.Count);
        Assert.Equal(3, streamed);
        Assert.Equal(2, replica.Commands.Count(c => TableScripts.IsData(c.Text)));
        Assert.Equal(primary, TableFactory.Instance.Primary.Commands.Count);
    }
}
