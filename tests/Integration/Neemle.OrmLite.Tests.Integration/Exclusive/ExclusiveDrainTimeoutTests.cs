
namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// AC-141-05, one real case: the timeout passing while a unit of work is still open throws TimeoutException and strands
// nothing; the callers it held back go on while that unit of work is still open, and the next acquisition is granted
// once it ends.
public abstract class ExclusiveDrainTimeoutCases(string provider)
{
    [SkippableFact(DisplayName = "AC-141-05 a timeout during the drain throws TimeoutException, lowers the gate so another" +
        " flow reads at once while the unit of work is still open, and leaves the next acquisition grantable")]
    public async Task Timeout_during_drain()
    {
        await using var db = await ExclusiveDatabase.OpenAsync(provider);
        var unit = await UnitOfWork.BeginAsync(db.Context).Within();
        await Waits.ExecAsync(unit.Connection,
            "INSERT INTO it_join_authors (id, name) VALUES ('30000000-0000-0000-0000-000000000009', 'Dune')",
            unit.Transaction);
        // Long enough for the read below to be found waiting at the gate (one margin) before the timeout passes.
        var acquire = db.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = Waits.Margin * 5 });
        var held = await Waits.ReaderAtTheGateAsync(db.Context);

        var timeout = await Assert.ThrowsAsync<TimeoutException>(() => acquire.Within());

        Assert.Null(timeout.InnerException);
        await (await held.Within()).DisposeAsync();
        Assert.Equal(3, await Waits.ReadCountAsync(db.Context).Within());
        await unit.CommitAsync();
        await unit.DisposeAsync();
        await using var next = await db.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(20) }).Within();
    }
}

public sealed class SqliteExclusiveDrainTimeoutTests() : ExclusiveDrainTimeoutCases("sqlite");

public sealed class PostgresExclusiveDrainTimeoutTests() : ExclusiveDrainTimeoutCases("postgres");
