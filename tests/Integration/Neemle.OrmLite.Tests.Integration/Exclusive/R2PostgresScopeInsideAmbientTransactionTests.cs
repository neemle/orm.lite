// Provenance (ORML-141, FULL, round 2): reviewer-authored test source, placed unchanged except this header, the removal of the
// Skip constant and its use, and the unskipped attribute. It was held for ORML-443 and is admitted unskipped with the fix, which
// is part of this item: the exclusive scope's connection is opened with the ambient transaction suppressed. It failed on both
// legs before the fix (TimeoutException after 3 s).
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
        // Fails on the server (VACUUM cannot run inside a transaction block), which is the state the release must survive.
        await Assert.ThrowsAnyAsync<Exception>(() => scope.Maintenance.VacuumAsync().Within());
        await scope.DisposeAsync();

        // The ambient transaction is still open (not completed) when another session asks for the same lock.
        await using var second = await db.SecondAsync();
        await using var next = await second.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(3) }).Within();
    }
}
