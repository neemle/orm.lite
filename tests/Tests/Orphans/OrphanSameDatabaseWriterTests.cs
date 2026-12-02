using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Orphans;

// ORML-152, AC-152-02: the control beside F3_Unrelated_writer_must_not_disable_soft_replacement (which stays HELD, and is
// not edited). A writer holding an open UPDATE of an unrelated table in the SAME database still stops history-backed
// SoftDelete: an uncommitted catalog row of another transaction leaves no lock and looks like plain DML, so the check
// cannot tell it apart; admitting it needs the opt-in contract of ORML-448. Server-only, listed in tests/skip-witness.txt.
[Collection("Graph")]
public sealed class OrphanSameDatabaseWriterTests
{
    [SkippableFact]
    public async Task A_writer_open_in_the_same_database_still_refuses_the_replacement_until_it_ends()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        await OrphanSoftScenario.SeedAsync(harness.A);
        await using var writer = await harness.OpenWriterAsync(harness.AName);
        await harness.AssertHoldingAsync(writer, harness.AName);

        // UnverifiedEffects/RolledBack is the code of many refusal sites, so show which one fired: the in-flight check's
        // own statement finds the writer, and the prepared-transaction check finds nothing.
        Assert.Equal(1, await harness.RowsAsync(harness.AName, PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites2));
        Assert.Equal(0, await harness.RowsAsync(harness.AName, PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites3));
        var refused = Assert.IsType<OrphanException>(
            await Record.ExceptionAsync(() => OrphanSoftScenario.ReplaceAsync(harness.A)));
        Assert.Equal((OrphanError.UnverifiedEffects, OrphanOutcome.RolledBack), (refused.Error, refused.Outcome));
        // Refused before any replacement mutation: the rows are as seeded and no history row exists.
        await OrphanSoftScenario.AssertUntouchedAsync(harness.A);
        await harness.AssertHoldingAsync(writer, harness.AName);

        await writer.DisposeAsync();
        Assert.Equal(0, await harness.RowsAsync(harness.AName, PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites2));
        await OrphanSoftScenario.AssertCommittedAsync(harness.A, await OrphanSoftScenario.ReplaceAsync(harness.A));
    }
}
