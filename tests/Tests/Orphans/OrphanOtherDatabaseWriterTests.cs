using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Orphans;

// ORML-152, AC-152-01: a writer holding an open transaction in ANOTHER database of the same server no longer stops
// history-backed SoftDelete. Server-only, listed in tests/skip-witness.txt. On a server-wide check this is red (the
// replacement refuses with UnverifiedEffects); with the check limited to the current database it commits.
[Collection("Graph")]
public sealed class OrphanOtherDatabaseWriterTests
{
    [SkippableFact]
    public async Task A_writer_open_in_another_database_does_not_stop_the_replacement()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        await OrphanSoftScenario.SeedAsync(harness.A);
        // The control: B's writer has run an UPDATE, so it shows a transaction id and database B while A is replaced.
        await using var writer = await harness.OpenWriterAsync(harness.BName);
        await harness.AssertHoldingAsync(writer, harness.BName);

        // The in-flight check itself admits: it finds no row for B's writer, and so does the prepared-transaction check.
        Assert.Equal(0, await harness.RowsAsync(harness.AName, PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites2));
        Assert.Equal(0, await harness.RowsAsync(harness.AName, PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites3));

        var result = await OrphanSoftScenario.ReplaceAsync(harness.A);

        await OrphanSoftScenario.AssertCommittedAsync(harness.A, result);
        // The writer was neither stopped nor changed: it is still open, still holds its id and still sees its update.
        await harness.AssertHoldingAsync(writer, harness.BName);
        Assert.Equal(1, await writer.OwnValueAsync());
        await writer.DisposeAsync();
        await using var reader = await harness.OpenWriterAsync(harness.BName, write: false);
        Assert.Equal(0, await reader.OwnValueAsync());
    }
}
