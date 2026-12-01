namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// AC-141-06 on a real database: whatever ends the holder's code (an exception, a cancellation), the scope releases
// everything and the callers it held back resume.
public abstract class ExclusiveHolderFailureCases(string provider)
{
    private static readonly ExclusiveRequest Request = new() { Timeout = TimeSpan.FromSeconds(20) };

    [SkippableFact(DisplayName = "AC-141-06 a holder that throws inside await using releases the scope: the blocked read" +
        " resumes and the next acquisition is granted")]
    public async Task Holder_throws()
    {
        await using var db = await ExclusiveDatabase.OpenAsync(provider);
        Task<long> blocked = null!;
        var failure = new InvalidOperationException("holder");

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await using var scope = await db.Maintenance.AcquireExclusiveAsync(Request).Within();
            blocked = Waits.ReadCountAsync(db.Context);
            await Waits.StaysPending(blocked);
            throw failure;
        });

        Assert.Same(failure, thrown);
        Assert.Equal(3, await blocked.Within());
        await using var next = await db.Maintenance.AcquireExclusiveAsync(Request).Within();
    }

    [SkippableFact(DisplayName = "AC-141-06 a holder cancelled inside its maintenance call releases the scope on disposal" +
        " and the blocked read resumes")]
    public async Task Holder_cancelled()
    {
        await using var db = await ExclusiveDatabase.OpenAsync(provider);
        using var cancellation = new CancellationTokenSource();
        Task<long> blocked = null!;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await using var scope = await db.Maintenance.AcquireExclusiveAsync(Request).Within();
            blocked = Waits.ReadCountAsync(db.Context);
            await cancellation.CancelAsync();
            await scope.Maintenance.VacuumAsync(ct: cancellation.Token);
        });

        Assert.Equal(3, await blocked.Within());
        await using var next = await db.Maintenance.AcquireExclusiveAsync(Request).Within();
    }

    [SkippableFact(DisplayName = "AC-141-06 disposing the scope twice is a no-op, and its Maintenance after disposal throws" +
        " ObjectDisposedException")]
    public async Task Dispose_twice()
    {
        await using var db = await ExclusiveDatabase.OpenAsync(provider);
        var scope = await db.Maintenance.AcquireExclusiveAsync(Request).Within();

        await scope.DisposeAsync();
        await scope.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => scope.Maintenance);
        Assert.Equal(3, await Waits.ReadCountAsync(db.Context).Within());
    }
}

public sealed class SqliteExclusiveHolderFailureTests() : ExclusiveHolderFailureCases("sqlite");

public sealed class PostgresExclusiveHolderFailureTests() : ExclusiveHolderFailureCases("postgres");
