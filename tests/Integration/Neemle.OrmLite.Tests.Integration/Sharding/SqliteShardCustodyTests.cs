using Microsoft.Data.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Sharding;

// ORML-133 AC-133-06 on real files: an operation that fails or is cancelled gives back its writer gate, its connection
// and its transaction, keeps the primary failure as it was, and leaves the other file and the rows exactly as they
// were. The sharded surface has no caller-supplied source, connection or transaction, so there is nothing borrowed to
// hand back.
public sealed class SqliteShardCustodyTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    // Whether another connection can take the file's write lock right now: a leaked transaction would hold it.
    private static void RequireWriteLockFree(string path)
    {
        using var probe = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false, DefaultTimeout = 1,
        }.ConnectionString);
        probe.Open();
        using var begin = probe.CreateCommand();
        begin.CommandText = "BEGIN IMMEDIATE";
        begin.ExecuteNonQuery();
        begin.CommandText = "ROLLBACK";
        begin.ExecuteNonQuery();
    }

    [Fact(DisplayName
        = "a statement that fails keeps its own exception, leaks no lock or gate and changes no other file")]
    public async Task Failing_statement_cleans_up_and_keeps_the_primary_failure()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.InitializedAsync();
        var id = Guid.NewGuid();
        await table.InsertAsync(ShardHarness.Order(0, "first", id));
        await table.InsertAsync(ShardHarness.Order(1, "other"));
        var other = ShardOracle.Hash(h.PathOf(1));

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => table.InsertAsync(ShardHarness.Order(2, "dup", id)));

        Assert.IsNotType<ShardingRefusedException>(failure);
        RequireWriteLockFree(h.PathOf(0));
        await table.InsertAsync(ShardHarness.Order(2, "after")).WaitAsync(Patience);
        Assert.Equal(["first", "after"], ShardOracle.Rows(h.PathOf(0)).OrderBy(r => r.Note == "after").Select(r
            => r.Note));
        Assert.Equal(other, ShardOracle.Hash(h.PathOf(1)));
    }

    [Fact(DisplayName
        = "a token cancelled before the call starts nothing; one cancelled while it waits for the file's writer " +
            "gate gives it back")]
    public async Task Cancellation_leaves_no_row_and_no_leaked_gate()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.InitializedAsync();
        using var already = new CancellationTokenSource();
        await already.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => table.InsertAsync(ShardHarness.Order(0, "never"),
            already.Token));

        // Another unit of work holds the same file's writer gate (the gate is keyed by the file), so the call waits.
        await using var holder = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path
            = h.PathOf(0) });
        var unit = await UnitOfWork.BeginAsync(holder);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => table.InsertAsync(ShardHarness.Order(0, "cancelled-while-waiting"), timeout.Token));
        await unit.DisposeAsync();

        await table.InsertAsync(ShardHarness.Order(0, "after")).WaitAsync(Patience);
        RequireWriteLockFree(h.PathOf(0));
        Assert.Equal(["after"], ShardOracle.Rows(h.PathOf(0)).Select(r => r.Note));
        Assert.Empty(ShardOracle.Rows(h.PathOf(1)));
    }

    [Fact(DisplayName = "disposing the table twice is safe and an operation after it is refused, not run")]
    public async Task Disposal_is_idempotent_and_final()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        var table = await h.InitializedAsync();

        await table.DisposeAsync();
        await table.DisposeAsync();

        var refusal = await Assert.ThrowsAsync<ShardingRefusedException>(()
            => table.InsertAsync(ShardHarness.Order(0)));
        Assert.Equal(ShardingRefusalKind.Disposed, refusal.Kind);
        Assert.Empty(ShardOracle.Rows(h.PathOf(0)));
    }

    [Fact(DisplayName = "two tables over the same files serialize on each file's gate and lose no row")]
    public async Task Concurrent_writers_lose_no_row()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var first = await h.InitializedAsync();
        await using var second = await h.OpenAsync();
        var rows = Enumerable.Range(0, 20).Select(k => ShardHarness.Order(k)).ToList();

        await Task.WhenAll(rows.Select((r, i) => (i % 2 == 0 ? first : second).InsertAsync(r))).WaitAsync(Patience);

        Assert.Equal(20, ShardOracle.Rows(h.PathOf(0)).Count + ShardOracle.Rows(h.PathOf(1)).Count);
    }
}
