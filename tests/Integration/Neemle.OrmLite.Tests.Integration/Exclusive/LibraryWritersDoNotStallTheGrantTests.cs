namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// ORML-141 round 1 (L1 / QA F2) through the library alone, on a real SQLite file: a unit of work is open, an autocommit
// write of every owned kind is queued for the writer gate, a second short unit of work has leased its connection and waits
// for the writer gate too, and then an acquisition starts. Before the writer pass the acquirer waited for the second unit
// while the unit waited for the writer gate and the write held it, waiting at the raised gate: the Timeout passed, or the
// writer gate's busy timeout threw SqliteException into an ordinary unit of work. Now the flows finish in turn, the scope is
// granted well before the Timeout, and a read that started after the acquisition still waits for the scope.
public sealed class LibraryWritersDoNotStallTheGrantTests
{
    public static TheoryData<OwnedWrite> Kinds => OwnedWrites.All;

    [Theory(DisplayName = "the grant does not wait for the Timeout when an owned write of each kind and a second unit of work queue for" +
        " the writer gate behind an open unit of work: no SqliteException, both flows done before the grant, a later read waits")]
    [MemberData(nameof(Kinds))]
    public async Task Queued_writers_finish_before_the_grant(OwnedWrite kind)
    {
        await using var db = await ExclusiveDatabase.OpenAsync("sqlite");
        // Once beforehand, so that the first use of the write path (its compiled pieces) is not what decides whether the write
        // is already queued for the writer gate, ahead of the second unit of work, when the open unit of work ends.
        await OwnedWrites.RunAsync(kind, db.Context).Within();
        var first = await UnitOfWork.BeginAsync(db.Context).Within();
        var write = OwnedWrites.RunAsync(kind, db.Context);
        await Waits.StaysPending(write);
        var second = Task.Run(async () =>
        {
            await using var unit = await UnitOfWork.BeginAsync(db.Context);
            await unit.CommitAsync();
        });
        await Waits.StaysPending(second);

        var acquiring = db.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(60) });
        var fourth = await Waits.ReaderAtTheGateAsync(db.Context);
        await Waits.StaysPending(acquiring);
        await first.CommitAsync();
        await first.DisposeAsync();
        var scope = await acquiring.WaitAsync(TimeSpan.FromSeconds(20));

        // Both flows finish while the scope is still held: they were let through before the grant. A flow that had to
        // wait for the scope's disposal would hang here until the wait bound.
        await Task.WhenAll(write, second).Within();
        await Waits.StaysPending(fourth);
        await scope.DisposeAsync();
        await using var admitted = await fourth.Within();
    }
}
