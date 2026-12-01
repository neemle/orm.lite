
namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// AC-141-03 on a real database: while the scope is held an ORM read, a unit of work and a maintenance call, from other
// flows and from a second context on the same database, wait and complete after the scope is disposed; a cancelled
// waiter leaves nothing behind; a different database goes on; and the holder's own maintenance is not stuck behind
// another flow's maintenance call that holds the writer gate while it waits.
public abstract class ExclusiveWaiterCases(string provider)
{
    private static readonly ExclusiveRequest Request = new() { Timeout = TimeSpan.FromSeconds(20) };

    [SkippableFact(DisplayName = "AC-141-03 a read, a unit of work and a maintenance call from other flows and from a" +
        " second context all wait while the scope is held and complete after it is disposed")]
    public async Task Others_wait_until_dispose()
    {
        await using var db = await ExclusiveDatabase.OpenAsync(provider);
        var second = await db.SecondAsync();
        var scope = await db.Maintenance.AcquireExclusiveAsync(Request).Within();

        var read = Waits.ReadCountAsync(db.Context);
        var begin = UnitOfWork.BeginAsync(db.Context);
        var maintenance = db.Context.Maintenance.VacuumAsync();
        var secondRead = Waits.ReadCountAsync(second);
        var secondBegin = UnitOfWork.BeginAsync(second);
        var secondMaintenance = second.Maintenance.VacuumAsync();

        await Task.WhenAll(new Task[] { read, begin, maintenance, secondRead, secondBegin, secondMaintenance }
            .Select(Waits.StaysPending));
        await scope.DisposeAsync();
        Assert.Equal(3, await read.Within());
        Assert.Equal(3, await secondRead.Within());
        // Whichever begin the writer gate serves first holds it until its unit is committed, so the units are committed as
        // they begin, never in a fixed order (the second context's begin may well be the first served).
        var begins = new List<Task<UnitOfWork>> { begin, secondBegin };
        while (begins.Count > 0)
        {
            var begun = await Task.WhenAny(begins).Within();
            begins.Remove(begun);
            await using var unit = await begun;
            await unit.CommitAsync();
        }
        Assert.Equal(MaintenanceStatus.Completed, (await maintenance.Within()).Status);
        Assert.Equal(MaintenanceStatus.Completed, (await secondMaintenance.Within()).Status);
    }

    [SkippableFact(DisplayName = "AC-141-03 a waiter whose token is cancelled throws OperationCanceledException and leaves" +
        " nothing behind: the scope's disposal and the next acquisition are not held up by it")]
    public async Task Cancelled_waiter_leaves_nothing()
    {
        await using var db = await ExclusiveDatabase.OpenAsync(provider);
        var scope = await db.Maintenance.AcquireExclusiveAsync(Request).Within();
        using var cancellation = new CancellationTokenSource();
        var cancelled = Waits.ReadCountAsync(db.Context, cancellation.Token);
        var patient = Waits.ReadCountAsync(db.Context);
        await Waits.StaysPending(cancelled);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.Within());
        await scope.DisposeAsync();
        Assert.Equal(3, await patient.Within());
        await using var next = await db.Maintenance.AcquireExclusiveAsync(Request).Within();
    }

    [SkippableFact(DisplayName = "AC-141-03 a read, a write and an acquisition on a different database complete while" +
        " the first database's scope is held")]
    public async Task Unrelated_database_continues()
    {
        await using var held = await ExclusiveDatabase.OpenAsync(provider);
        await using var other = await ExclusiveDatabase.OpenAsync(provider);
        await using var scope = await held.Maintenance.AcquireExclusiveAsync(Request).Within();

        Assert.Equal(3, await Waits.ReadCountAsync(other.Context).Within());
        await using (var unit = await UnitOfWork.BeginAsync(other.Context).Within())
        {
            await Waits.ExecAsync(unit.Connection,
                "INSERT INTO it_join_authors (id, name) VALUES ('30000000-0000-0000-0000-000000000008', 'Elm')",
                unit.Transaction);
            await unit.CommitAsync();
        }
        await (await other.Maintenance.AcquireExclusiveAsync(Request).Within()).DisposeAsync();

        Assert.Equal(4, await other.CountAuthorsAsync());
    }

    [SkippableFact(DisplayName = "AC-141-03 ordering: the holder's maintenance completes while another flow's maintenance" +
        " call, which holds the writer gate and waits at the raised gate, is in flight")]
    public async Task Holder_is_not_stuck_behind_a_waiting_writer()
    {
        await using var db = await ExclusiveDatabase.OpenAsync(provider);
        var scope = await db.Maintenance.AcquireExclusiveAsync(Request).Within();
        var waiting = db.Context.Maintenance.VacuumAsync();
        await Waits.StaysPending(waiting);

        var vacuum = await scope.Maintenance.VacuumAsync().Within();

        Assert.Equal(MaintenanceStatus.Completed, vacuum.Status);
        await scope.DisposeAsync();
        Assert.Equal(MaintenanceStatus.Completed, (await waiting.Within()).Status);
    }
}

public sealed class SqliteExclusiveWaiterTests() : ExclusiveWaiterCases("sqlite");

public sealed class PostgresExclusiveWaiterTests() : ExclusiveWaiterCases("postgres");
