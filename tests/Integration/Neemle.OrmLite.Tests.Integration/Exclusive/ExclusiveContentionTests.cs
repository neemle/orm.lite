namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// AC-141-04 on a real database: two contexts on one database contend for the scope; the loser holds nothing when its
// timeout passes, and a retry is granted once the first is disposed.
public abstract class ExclusiveContentionCases(string provider)
{
    [SkippableFact(DisplayName = "AC-141-04 a second context's acquisition with a timeout of 200 ms throws TimeoutException" +
        " while the first holds, holds nothing, and a retry is granted after the first is disposed")]
    public async Task Second_acquirer_times_out()
    {
        await using var db = await ExclusiveDatabase.OpenAsync(provider);
        var second = await db.SecondAsync();
        var first = await db.Maintenance.AcquireExclusiveAsync().Within();

        var timeout = await Assert.ThrowsAsync<TimeoutException>(() => second.Maintenance
            .AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromMilliseconds(200) }).Within());

        Assert.Null(timeout.InnerException);
        Assert.DoesNotContain("Data Source", timeout.Message, StringComparison.OrdinalIgnoreCase);
        await first.DisposeAsync();
        await using var retry = await second.Maintenance.AcquireExclusiveAsync().Within();
    }

    [SkippableFact(DisplayName = "AC-141-04 an acquirer that waits behind the first without a timeout is granted when the" +
        " first is disposed")]
    public async Task Second_acquirer_waits()
    {
        await using var db = await ExclusiveDatabase.OpenAsync(provider);
        var second = await db.SecondAsync();
        var first = await db.Maintenance.AcquireExclusiveAsync().Within();
        var waiting = second.Maintenance.AcquireExclusiveAsync();

        await Waits.StaysPending(waiting);
        await first.DisposeAsync();

        await using var granted = await waiting.Within();
    }
}

public sealed class SqliteExclusiveContentionTests() : ExclusiveContentionCases("sqlite");

public sealed class PostgresExclusiveContentionTests() : ExclusiveContentionCases("postgres");
