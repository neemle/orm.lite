using Microsoft.Data.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// AC-137-06/07/08: the gate as an ordinary write takes it, cancellation, and refusals on a real SQLite file.
public sealed class SqliteGateTests
{
    [Fact(DisplayName = "a writing operation waits for a unit of work holding the writer gate, as an ordinary write" +
        " does, and then completes")]
    public async Task Waits_for_a_unit_of_work()
    {
        await using var db = await SqliteDatabase.WalAsync(busyTimeoutSeconds: 10);
        var (run, release) = await Wait.HoldGateAsync(db.Context);

        var call = db.Maintenance.CheckpointAsync();
        await Task.Delay(300);
        var waited = !call.IsCompleted;
        release.SetResult();
        await run;
        await call;

        Assert.True(waited, "the checkpoint did not wait for the writer gate");
        Assert.NotEmpty(db.Sink.Maintenance);
    }

    [Fact(DisplayName = "when the gate stays taken past the busy timeout the call throws what an ordinary write" +
        " throws")]
    public async Task Gate_timeout_is_the_ordinary_exception()
    {
        await using var db = await SqliteDatabase.WalAsync(busyTimeoutSeconds: 1);
        var (run, release) = await Wait.HoldGateAsync(db.Context);

        var maintenance = await Assert.ThrowsAsync<SqliteException>(() => db.Maintenance.CheckpointAsync());
        var ordinary = await Assert.ThrowsAsync<SqliteException>(async () => { await using var unit =
            await UnitOfWork.BeginAsync(db.Context); });
        release.SetResult();
        await run;

        Assert.Equal(ordinary.SqliteErrorCode, maintenance.SqliteErrorCode);
        Assert.Equal(ordinary.Message, maintenance.Message);
        Assert.Empty(db.Sink.Maintenance);
    }

    [Fact(DisplayName = "a token already cancelled throws OperationCanceledException and opens no connection")]
    public async Task Pre_cancelled()
    {
        await using var db = await SqliteDatabase.WalAsync();
        var (maintenance, source) = db.With(db.Context.Provider);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => maintenance.CheckpointAsync(ct: cts.Token));

        Assert.Equal(0, source.Opens);
        Assert.Empty(db.Sink.Maintenance);
    }

    [Fact(DisplayName = "a provider without the port is refused by capability with no connection opened")]
    public async Task Portless()
    {
        await using var db = await SqliteDatabase.WalAsync();
        var (maintenance, source) = db.With(new Portless());

        await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => maintenance.CheckpointAsync());

        Assert.Equal(0, source.Opens);
    }

    [Fact(DisplayName = "a port that renders nothing fails with NotSupportedException before any connection opens")]
    public async Task Bare_port()
    {
        await using var db = await SqliteDatabase.WalAsync();
        var (maintenance, source) = db.With(new BareSqlite());

        await Assert.ThrowsAsync<NotSupportedException>(() => maintenance.CheckpointAsync());

        Assert.Equal(0, source.Opens);
    }

    [Fact(DisplayName = "a port that renders but cannot read the answer fails with NotSupportedException after the" +
        " command ran")]
    public async Task Render_only_port()
    {
        await using var db = await SqliteDatabase.WalAsync();
        var (maintenance, source) = db.With(new RenderOnly());

        await Assert.ThrowsAsync<NotSupportedException>(() => maintenance.CheckpointAsync());

        Assert.Equal(1, source.Opens);
        Assert.Single(db.Sink.Maintenance);
    }

    private sealed class RenderOnly : ISqlProvider, IMaintenanceProvider
    {
        public string Id => "render-only";

        public CapabilitySet Capabilities => Neemle.OrmLite.Sqlite.SqliteProvider.Instance.Capabilities;

        public ISerializer CreateSerializer() => Neemle.OrmLite.Sqlite.SqliteProvider.Instance.CreateSerializer();

        public string RenderCheckpoint() => ((IMaintenanceProvider)Neemle.OrmLite.Sqlite.SqliteProvider.Instance)
            .RenderCheckpoint();

    }
}
