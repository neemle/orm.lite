// Provenance (ORML-141, FULL, round 2): reviewer-authored test source, placed unchanged except this header. It runs against
// the head 963e6221; a failing result is routed per section 803.8 and the test is never deleted or weakened.
// Reviewer R2-2 (round 2, adversarial). Proposed test, not run (no dotnet in this review).
// Claim: WriterPass is recorded with AsyncLocal in the context of the method that calls SqliteProvider.EnterWriteAsync
// (SqliteProvider.cs:112-116). UnitOfWork.BeginCoreAsync (UnitOfWork.cs:53-75) is an async method that calls
// BeginTransactionAsync -> EnterWriteAsync. When the writer gate is free and the open completes synchronously, the
// pass stays in the caller's execution context, so the unit's own nested entries (a read on a second connection) are
// admitted at a raised gate. When the writer gate is contended, BeginCoreAsync suspends, the pass lives only in its
// continuation, and the caller's flow has no pass: the same nested read waits at the raised gate (the documented R1).
// Expected: the nested read has the same outcome in both cases. Actual (reasoned, not run): it differs.
namespace Neemle.OrmLite.Tests.Integration.Exclusive;

public sealed class R2UnitOfWorkPassVisibilityTests
{
    [SkippableFact(DisplayName = "R2-2 a nested read from the flow of an open unit of work is admitted at a raised gate" +
        " the same way whether or not the unit had to wait for the writer gate to begin")]
    public async Task Nested_read_of_a_unit_of_work_flow_does_not_depend_on_writer_gate_contention()
    {
        var uncontended = await NestedReadAdmittedAsync(contended: false);
        var contended = await NestedReadAdmittedAsync(contended: true);
        Assert.Equal(uncontended, contended);
    }

    private static async Task<bool> NestedReadAdmittedAsync(bool contended)
    {
        await using var db = await ExclusiveDatabase.OpenAsync("sqlite", o => o.BusyTimeoutSeconds = 5);
        UnitOfWork unit;
        if (contended)
        {
            // Another flow holds the writer gate; the unit's BEGIN waits for it inside BeginCoreAsync.
            var holder = await db.Context.Provider.EnterWriteAsync(db.Context.DataSource);
            var begin = UnitOfWork.BeginAsync(db.Context);
            await Waits.StaysPending(begin);
            await holder!.DisposeAsync();
            unit = await begin.Within();
        }
        else unit = await UnitOfWork.BeginAsync(db.Context).Within();

        var acquire = db.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(5) });
        await Waits.StaysPending(acquire);
        // A read on a second connection of the same flow, started while the acquisition is pending.
        var read = Waits.ReadCountAsync(db.Context);
        var admitted = await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(1))) == read;

        await unit.CommitAsync();
        await unit.DisposeAsync();
        var scope = await acquire.Within();
        await scope.DisposeAsync();
        await read.Within();
        return admitted;
    }
}
