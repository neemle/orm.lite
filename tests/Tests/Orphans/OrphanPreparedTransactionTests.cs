using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Orphans;

// ORML-152, AC-152-03: the prepared-transaction check is unchanged. A prepared transaction has no backend, so
// pg_stat_activity never shows it and it keeps its own statement, limited to the current database: one prepared in this
// database still refuses the history-backed SoftDelete, one prepared in another database does not. Server-only, listed in
// tests/skip-witness.txt. A server with max_prepared_transactions=0 FAILS the first assertion (it never skips): the
// pair would otherwise stop proving anything, and tests/compose.yaml sets the value the CI server needs.
[Collection("Graph")]
public sealed class OrphanPreparedTransactionTests
{
    private static string Gid() => "orml152_" + Guid.NewGuid().ToString("N");

    [SkippableFact]
    public async Task A_prepared_transaction_in_this_database_refuses_the_replacement_until_it_ends()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        await harness.RequirePreparedTransactionsAsync();
        await OrphanSoftScenario.SeedAsync(harness.A);
        try
        {
            await using (var writer = await harness.OpenWriterAsync(harness.AName))
                await writer.PrepareAsync(Gid());
            Assert.Equal(1L, await harness.PreparedCountAsync());
            // The prepared-transaction check is what fires: its statement finds the transaction, the in-flight statement
            // finds no session (a prepared transaction has no backend).
            Assert.Equal(1, await harness.RowsAsync(harness.AName, PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites3));
            Assert.Equal(0, await harness.RowsAsync(harness.AName, PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites2));

            var refused = Assert.IsType<OrphanException>(
                await Record.ExceptionAsync(() => OrphanSoftScenario.ReplaceAsync(harness.A)));
            Assert.Equal((OrphanError.UnverifiedEffects, OrphanOutcome.RolledBack), (refused.Error, refused.Outcome));
            await OrphanSoftScenario.AssertUntouchedAsync(harness.A);

            await harness.RollbackPreparedAsync(harness.AName);
            Assert.Equal(0, await harness.RowsAsync(harness.AName, PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites3));
            await OrphanSoftScenario.AssertCommittedAsync(harness.A, await OrphanSoftScenario.ReplaceAsync(harness.A));
        }
        finally
        {
            await harness.RollbackPreparedAsync(harness.AName);
            Assert.Equal(0L, await harness.PreparedCountAsync());
        }
    }

    [SkippableFact]
    public async Task A_prepared_transaction_in_another_database_does_not_stop_the_replacement()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        await harness.RequirePreparedTransactionsAsync();
        await OrphanSoftScenario.SeedAsync(harness.A);
        try
        {
            await using (var writer = await harness.OpenWriterAsync(harness.BName))
                await writer.PrepareAsync(Gid());
            Assert.Equal(1L, await harness.PreparedCountAsync());
            // The one in B is invisible to A's prepared-transaction check, and it is no session for the in-flight one.
            Assert.Equal(0, await harness.RowsAsync(harness.AName, PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites3));
            Assert.Equal(0, await harness.RowsAsync(harness.AName, PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites2));

            await OrphanSoftScenario.AssertCommittedAsync(harness.A, await OrphanSoftScenario.ReplaceAsync(harness.A));
        }
        finally
        {
            await harness.RollbackPreparedAsync(harness.BName);
            Assert.Equal(0L, await harness.PreparedCountAsync());
        }
    }
}
