// Provenance (ORML-141, FULL, round 2): reviewer-authored test source, placed unchanged except this header. It runs against
// the head 963e6221; a failing result is routed per section 803.8 and the test is never deleted or weakened.
// Reviewer R2-5 (round 2, adversarial). Proposed test, not run (no dotnet in this review).
// Claim: AcquireExclusiveAsync on a scope's own OrmMaintenance (scope.Maintenance) is public and only checks that the
// scope is live (OrmMaintenance.Exclusive.cs:28). It then serializes on the same DatabaseGate slot the scope holds
// (SerializeAsync, DatabaseGate.cs:92-96), so the call waits for the holder's own scope and only a Timeout or token ends
// it. Expected (a refusal, documented nowhere as a wait): an immediate refusal. Actual: TimeoutException after the timeout.
namespace Neemle.OrmLite.Tests.Integration.Exclusive;

public sealed class R2ScopeReacquireTests
{
    [SkippableFact(DisplayName = "R2-5 acquiring again through a scope's own maintenance is refused, not left to wait on the" +
        " scope's own serialization slot")]
    public async Task Acquire_through_a_live_scope_is_refused_rather_than_waiting_for_itself()
    {
        await using var db = await ExclusiveDatabase.OpenAsync("sqlite");
        var scope = await db.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(20) }).Within();
        try
        {
            var again = scope.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromMilliseconds(300) });
            var failure = await Assert.ThrowsAnyAsync<Exception>(() => again.Within());
            Assert.IsNotType<TimeoutException>(failure);
        }
        finally
        {
            await scope.DisposeAsync();
        }
    }
}
