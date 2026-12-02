// Provenance (ORML-141, FULL, round 2): reviewer-authored test source, placed as admitted except this header, the removal of the
// Skip constant and its use, and ONE corrected step. It was held for ORML-443 and is admitted unskipped with the fix, which is
// part of this item: the exclusive scope's connection is opened with the ambient transaction suppressed. Before the fix it failed
// on both legs with TimeoutException after 3 s (run 46773498093). The admitted step asserted that VACUUM on the scope throws; it
// throws only while the scope's connection is enlisted in the ambient transaction (PostgreSQL refuses VACUUM in a transaction
// block), which is the defect itself, so with the fix it completes and the assertion failed with "No exception was thrown"
// (run 46773603432, 204 ms, before the lock check was reached). The step now accepts either outcome, and the new second test
// asserts the corrected behaviour (VACUUM completes: the scope's session is outside the ambient transaction).
// Reviewer R2-4 (round 2, adversarial). Proposed test, not run (no dotnet, no PostgreSQL in this review).
// Claim: CreateExclusiveDataSource (PostgresProviderFactory.cs:28-32) only sets Pooling=false. Npgsql's Enlist option
// keeps its default (true), so a scope connection opened inside a System.Transactions ambient transaction is enlisted.
// On enlistment Npgsql may run its own BEGIN, and a session whose transaction is still open is kept until the ambient
// transaction completes. A failing command inside that transaction (here VACUUM, which PostgreSQL refuses inside a
// transaction block) aborts it, so the release command in ExclusiveScope.DisposeAsync fails (swallowed, as designed,
// OrmMaintenance.Exclusive.cs:130), and the session that holds pg_advisory_lock survives the scope's disposal.
// Expected: after the scope is disposed another context acquires the lock at once. Actual (unverified): the second
// acquisition waits until its Timeout. Confidence in the Npgsql behaviour is moderate; this is the test that decides it.
using System.Transactions;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

public sealed class R2PostgresScopeInsideAmbientTransactionTests
{
    [SkippableFact(DisplayName = "R2-4 a PostgreSQL scope acquired and then failed inside an ambient transaction releases" +
        " the advisory lock when disposed, even though the ambient transaction is not completed")]
    public async Task Scope_disposed_inside_an_open_ambient_transaction_releases_the_server_lock()
    {
        await using var db = await ExclusiveDatabase.OpenAsync("postgres");
        using var ambient = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);

        var scope = await db.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(20) }).Within();
        // Where the connection is enlisted this fails on the server (VACUUM cannot run inside a transaction block) and aborts the
        // transaction, the state the release must survive; where it is not, it completes. Either way the lock must go with the
        // scope. A hang is not an outcome to swallow.
        try
        {
            await scope.Maintenance.VacuumAsync().Within();
        }
        catch (Exception failure) when (failure is not TimeoutException)
        {
        }
        await scope.DisposeAsync();

        // The ambient transaction is still open (not completed) when another session asks for the same lock.
        await using var second = await db.SecondAsync();
        await using var next = await second.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(3) }).Within();
    }

    [SkippableFact(DisplayName = "R2-4 a PostgreSQL scope acquired inside an ambient transaction runs on a session of its own, outside that" +
        " transaction: VACUUM, which no transaction block allows, completes")]
    public async Task Scope_session_is_outside_the_ambient_transaction()
    {
        await using var db = await ExclusiveDatabase.OpenAsync("postgres");
        using var ambient = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);

        await using var scope = await db.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(20) }).Within();

        await scope.Maintenance.VacuumAsync().Within();
    }
}
