using Neemle.OrmLite.Generated;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// AC-141-02 on a real database: the acquisition waits for a unit of work with an uncommitted write and for an open
// streamed reader, a read that starts after it began waits at the gate, and the scope is granted once both are gone.
public abstract class ExclusiveDrainCases(string provider)
{
    [SkippableFact(DisplayName = "AC-141-02 the grant waits for a unit of work with an uncommitted write and an open" +
        " streamed reader; a read started after the acquisition began waits and completes only after the scope is" +
        " disposed")]
    public async Task Drain_and_barrier()
    {
        await using var db = await ExclusiveDatabase.OpenAsync(provider);
        var unit = await UnitOfWork.BeginAsync(db.Context).Within();
        await Waits.ExecAsync(unit.Connection,
            "INSERT INTO it_join_authors (id, name) VALUES ('30000000-0000-0000-0000-000000000009', 'Dune')",
            unit.Transaction);
        await using var stream = JoinAuthorOrm.Query(db.Context).OrderBy(x => x.Name).StreamAsync()
            .GetAsyncEnumerator();
        Assert.True(await stream.MoveNextAsync().AsTask().Within());

        var acquire = db.Maintenance.AcquireExclusiveAsync();
        var fourth = await Waits.ReaderAtTheGateAsync(db.Context);

        await Waits.StaysPending(acquire);
        await unit.CommitAsync();
        await unit.DisposeAsync();
        await Waits.StaysPending(acquire);
        await stream.DisposeAsync();
        var scope = await acquire.Within();
        await Waits.StaysPending(fourth);
        await scope.DisposeAsync();
        await using var admitted = await fourth.Within();
        Assert.Equal(4, await db.CountAuthorsAsync());
    }
}

public sealed class SqliteExclusiveDrainTests() : ExclusiveDrainCases("sqlite");

public sealed class PostgresExclusiveDrainTests() : ExclusiveDrainCases("postgres");
