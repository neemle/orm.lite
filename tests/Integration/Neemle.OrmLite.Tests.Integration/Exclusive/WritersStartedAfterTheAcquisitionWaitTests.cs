namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// AC-141-01, "new operations wait", for the library's own writes (the lane's probe G1): a write that STARTS after the
// acquisition began must not run before the scope is disposed, even when the writer gate frees while the acquisition
// drains. It waits for the scope like a read does, holding neither a ticket nor the writer gate.
public sealed class WritersStartedAfterTheAcquisitionWaitTests
{
    public static TheoryData<OwnedWrite> Kinds => OwnedWrites.All;

    [Theory(DisplayName = "an owned write of each kind that starts after the acquisition began waits until the scope is disposed, " +
        "although the writer gate frees while it drains, and the scope's own maintenance runs meanwhile")]
    [MemberData(nameof(Kinds))]
    public async Task Late_writers_wait_for_the_scope(OwnedWrite kind)
    {
        await using var db = await ExclusiveDatabase.OpenAsync("sqlite");
        var unit = await UnitOfWork.BeginAsync(db.Context).Within();
        var acquiring = db.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(60) });
        await Waits.StaysPending(acquiring);

        var write = OwnedWrites.RunAsync(kind, db.Context);
        await Waits.StaysPending(write);
        await unit.CommitAsync();
        await unit.DisposeAsync();
        var scope = await acquiring.WaitAsync(TimeSpan.FromSeconds(20));

        await Waits.StaysPending(write);
        await scope.Maintenance.AnalyzeAsync().Within();
        await scope.DisposeAsync();
        await write.Within();
    }
}
