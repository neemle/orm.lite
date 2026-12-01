// Provenance (ORML-141, FULL, round 2): reviewer-authored test source, placed unchanged except this header. It runs against
// the head 963e6221; a failing result is routed per section 803.8 and the test is never deleted or weakened.
// Reviewer R2-1 (round 2, adversarial). Proposed test, not run (no dotnet in this review).
// Claim: GateCheck.WaitAsync (OrmExec.cs:196, OrmExec.Entities.cs:191, StatementExecutor.cs:124, OrmMaintenance.cs:65)
// runs DatabaseGate.WaitLoweredAsync (DatabaseGate.cs:77-89) unconditionally while the gate is raised. That check does
// not consult WriterPass, so a flow that already holds a ticket AND the SQLite writer gate (here: the flow that opened a
// UnitOfWork) and issues an owned write (no connection of its own) waits at the raised gate with no bound. Without the
// acquisition the same nested write fails after the busy timeout with SqliteException (writer gate held by itself).
// Expected: SqliteException within about the busy timeout (the pass design lets a writer-gate holder through, and the
// nested writer-gate wait is bounded). Actual: the write is still pending when the acquisition is, until the
// acquisition's own Timeout passes.
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Joins;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

public sealed class R2OwnedWriteInsideUnitOfWorkTests
{
    [SkippableFact(DisplayName = "R2-1 an owned write issued by the flow that holds an open unit of work fails as busy" +
        " within the busy timeout while another acquisition is pending, rather than waiting at the raised gate")]
    public async Task Owned_write_by_the_unit_of_work_flow_is_not_held_at_the_raised_gate()
    {
        await using var db = await ExclusiveDatabase.OpenAsync("sqlite", o => o.BusyTimeoutSeconds = 1);
        var unit = await UnitOfWork.BeginAsync(db.Context).Within();
        try
        {
            // The unit's ticket is in force, so the acquisition raises the gate and waits for it to drain.
            var acquire = db.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(15) });
            await Waits.StaysPending(acquire);

            var write = JoinAuthorOrm.InsertAsync(db.Context,
                new JoinAuthor { Id = Guid.Parse("30000000-0000-0000-0000-0000000000a1"), Name = "Elm" });
            var finished = await Task.WhenAny(write, Task.Delay(TimeSpan.FromSeconds(5)));

            Assert.True(finished == write,
                "the owned write waits at the raised gate although its flow holds the writer gate; expected SqliteException (busy) within about 1 s");
            await Assert.ThrowsAsync<SqliteException>(() => write);
        }
        finally
        {
            await unit.DisposeAsync();
            // Granted once the unit has gone, or TimeoutException if this test failed and the acquisition ran out.
            var scope = await db.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(15) }).Within();
            await scope.DisposeAsync();
        }
    }
}
