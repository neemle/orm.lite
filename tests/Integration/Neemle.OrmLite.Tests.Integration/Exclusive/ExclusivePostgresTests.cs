using Npgsql;
using Neemle.OrmLite.Tests.Integration.Maintenance;
using MaintenancePostgres = Neemle.OrmLite.Tests.Integration.Maintenance.PostgresDatabase;
using MaintenanceSql = Neemle.OrmLite.Tests.Integration.Maintenance.Sql;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// AC-141-11 and AC-141-07: the PostgreSQL half. A raw session that holds the scope's advisory lock stands in for another
// process (a different gate, the same database lock), and pg_locks is the witness. The cross-session wait test is the
// first, because it is the detector for how Npgsql surfaces a cancelled enter command: the library maps it by the token
// that fired and never by a driver type, so the test fails at once if the driver stops raising what it raises today.
public sealed class ExclusivePostgresTests
{
    private const long Key = 5715715867062846284;

    private static readonly ExclusiveRequest Patient = new() { Timeout = TimeSpan.FromSeconds(20) };

    private static async Task<string> EnterTextAsync(MaintenancePostgres db)
    {
        await Task.CompletedTask;
        return ((IMaintenanceProvider)db.Context.Provider).RenderExclusiveEnter()!;
    }

    private static async Task<long> AdvisoryHeldAsync(MaintenancePostgres db, string extra = "")
    {
        await using var connection = await db.RawAsync();
        return await MaintenanceSql.LongAsync(connection, "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND granted"
            + " AND ((classid::bigint << 32) | objid::bigint) = " + Key + extra);
    }

    private static async Task HoldRawAsync(NpgsqlConnection raw, MaintenancePostgres db) =>
        await MaintenanceSql.ExecAsync(raw, await EnterTextAsync(db));

    [PostgresFact(DisplayName = "AC-141-11 another session holding the advisory lock: an acquisition with a Timeout throws" +
        " TimeoutException and one with a cancelled token throws OperationCanceledException, each leaving no lock of ours," +
        " the gate down, and the next acquisition granted once the other session lets go")]
    public async Task Cross_session_wait_is_bounded_by_the_token()
    {
        await using var db = await MaintenancePostgres.CreateAsync();
        await using var raw = await db.RawAsync();
        await HoldRawAsync(raw, db);

        var timeout = await Assert.ThrowsAsync<TimeoutException>(() => db.Maintenance
            .AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromMilliseconds(500) }).Within());
        using var cancellation = new CancellationTokenSource();
        var cancelled = db.Maintenance.AcquireExclusiveAsync(Patient, cancellation.Token);
        await Waits.StaysPending(cancelled);
        await cancellation.CancelAsync();
        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.Within());

        Assert.Null(timeout.InnerException);
        Assert.DoesNotContain("Host", timeout.Message, StringComparison.OrdinalIgnoreCase);
        Assert.IsNotType<TimeoutException>(thrown);
        Assert.Equal(1, await AdvisoryHeldAsync(db));
        await (await db.Context.DataSource.OpenConnectionAsync().AsTask().Within()).DisposeAsync();
        await MaintenanceSql.ExecAsync(raw, ((IMaintenanceProvider)db.Context.Provider).RenderExclusiveExit()!);
        await using var next = await db.Maintenance.AcquireExclusiveAsync(Patient).Within();
        Assert.Equal(1, await AdvisoryHeldAsync(db));
    }

    [PostgresFact(DisplayName = "AC-141-07 the scope's backend holds one advisory lock on the reserved key, VACUUM completes" +
        " on it, another context's acquisition waits until disposal, and no lock remains afterwards")]
    public async Task Grant_holds_one_advisory_lock()
    {
        await using var db = await MaintenancePostgres.CreateAsync();
        await db.ExecAsync("CREATE TABLE pg_grant (id integer PRIMARY KEY)");
        var alias = new NpgsqlConnectionStringBuilder(db.ConnectionString) { Host = "localhost" };
        var options = new OrmLiteOptions { Provider = "postgres", ConnectionString = alias.ConnectionString };
        await using var other = await OrmLite.OpenAsync(options);
        var scope = await db.Maintenance.AcquireExclusiveAsync(Patient).Within();

        Assert.Equal(1, await AdvisoryHeldAsync(db));
        var vacuum = await scope.Maintenance.VacuumAsync().Within();
        var waiting = other.Maintenance.AcquireExclusiveAsync(Patient);
        await Waits.StaysPending(waiting);
        await scope.DisposeAsync();
        await using var granted = await waiting.Within();

        Assert.Equal(MaintenanceStatus.Completed, vacuum.Status);
        await granted.DisposeAsync();
        Assert.Equal(0, await AdvisoryHeldAsync(db));
    }

    [PostgresFact(DisplayName = "AC-141-07 when the scope's backend is terminated DisposeAsync does not throw, the gate is" +
        " lowered and the next acquisition is granted")]
    public async Task Terminated_backend()
    {
        await using var db = await MaintenancePostgres.CreateAsync();
        var scope = await db.Maintenance.AcquireExclusiveAsync(Patient).Within();
        await using (var raw = await db.RawAsync())
        {
            var pid = await MaintenanceSql.LongAsync(raw, "SELECT pid FROM pg_locks WHERE locktype = 'advisory' AND granted");
            Assert.Equal(1, await MaintenanceSql.LongAsync(raw, "SELECT count(*) FROM (SELECT pg_terminate_backend(" + pid + ")) t"));
        }
        var late = db.Context.DataSource.OpenConnectionAsync().AsTask();

        await scope.DisposeAsync();

        await (await late.Within()).DisposeAsync();
        Assert.Equal(0, await AdvisoryHeldAsync(db));
        await using var next = await db.Maintenance.AcquireExclusiveAsync(Patient).Within();
    }

    [PostgresFact(DisplayName = "AC-141-08 the enter and the exit command are each one Maintenance event tagged Exclusive" +
        " with the provider's text and no connection text, and the enter command runs with no command timeout")]
    public async Task Enter_and_exit_are_diagnosed()
    {
        await using var db = await MaintenancePostgres.CreateAsync();

        await using (await db.Maintenance.AcquireExclusiveAsync(Patient).Within())
        {
        }

        var port = (IMaintenanceProvider)db.Context.Provider;
        Assert.Collection(db.Sink.Maintenance,
            enter => Assert.Equal((port.RenderExclusiveEnter(), MaintenanceOperation.Exclusive),
                (enter.Text, enter.Operation!.Value)),
            exit => Assert.Equal((port.RenderExclusiveExit(), MaintenanceOperation.Exclusive),
                (exit.Text, exit.Operation!.Value)));
        Assert.All(db.Sink.Maintenance, e => Assert.Null(e.Error));
        Assert.All(db.Sink.Maintenance, e => Assert.DoesNotContain("Host", e.ToString(), StringComparison.OrdinalIgnoreCase));
    }
}
