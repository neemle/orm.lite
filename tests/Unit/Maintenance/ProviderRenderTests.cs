using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.3: the provider renders its own command from descriptors only, with its own quoting.
public sealed class ProviderRenderTests
{
    private static IMaintenanceProvider Sqlite => SqliteProvider.Instance;

    private static IMaintenanceProvider Postgres => PostgresProvider.Instance;

    [Fact(DisplayName = "SQLite renders a TRUNCATE checkpoint, VACUUM, and checkpoints before VACUUM")]
    public void Sqlite_checkpoint_and_vacuum()
    {
        Assert.Equal("PRAGMA wal_checkpoint(TRUNCATE)", Sqlite.RenderCheckpoint());
        Assert.Equal("VACUUM", Sqlite.RenderVacuum());
        Assert.True(Sqlite.CheckpointsBeforeVacuum);
    }

    [Fact(DisplayName = "SQLite renders ANALYZE of the main schema or of one quoted table")]
    public void Sqlite_analyze()
    {
        Assert.Equal("ANALYZE main", Sqlite.RenderAnalyze(null));
        Assert.Equal("ANALYZE main.\"notes\"", Sqlite.RenderAnalyze(Fixtures.Table("notes")));
        Assert.Equal("ANALYZE main.\"no\"\"tes\"", Sqlite.RenderAnalyze(Fixtures.Table("no\"tes")));
    }

    [Fact(DisplayName = "SQLite renders REINDEX of the database, one quoted table or one quoted index")]
    public void Sqlite_reindex()
    {
        Assert.Equal("REINDEX", Sqlite.RenderReindex(null, null));
        Assert.Equal("REINDEX main.\"notes\"", Sqlite.RenderReindex(Fixtures.Table("notes"), null));
        Assert.Equal("REINDEX main.\"ix_notes\"", Sqlite.RenderReindex(null, Fixtures.Index("ix_notes")));
        Assert.Equal("REINDEX main.\"ix\"\"x\"", Sqlite.RenderReindex(null, Fixtures.Index("ix\"x")));
    }

    [Theory(DisplayName = "SQLite renders integrity_check asking for one finding more than kept, then foreign_key_check")]
    [InlineData(1, "PRAGMA integrity_check(2); PRAGMA foreign_key_check;")]
    [InlineData(100, "PRAGMA integrity_check(101); PRAGMA foreign_key_check;")]
    [InlineData(10_000, "PRAGMA integrity_check(10001); PRAGMA foreign_key_check;")]
    public void Sqlite_integrity(int max, string text) => Assert.Equal(text, Sqlite.RenderIntegrityCheck(max));

    [Fact(DisplayName = "PostgreSQL renders VACUUM, ANALYZE and REINDEX by the descriptor's name, and does not checkpoint before VACUUM")]
    public void Postgres_render()
    {
        Assert.Equal("VACUUM", Postgres.RenderVacuum());
        Assert.False(Postgres.CheckpointsBeforeVacuum);
        Assert.Equal("ANALYZE", Postgres.RenderAnalyze(null));
        Assert.Equal("ANALYZE \"notes\"", Postgres.RenderAnalyze(Fixtures.Table("notes")));
        Assert.Equal("REINDEX DATABASE", Postgres.RenderReindex(null, null));
        Assert.Equal("REINDEX TABLE \"notes\"", Postgres.RenderReindex(Fixtures.Table("notes"), null));
        Assert.Equal("REINDEX INDEX \"ix_notes\"", Postgres.RenderReindex(null, Fixtures.Index("ix_notes")));
        Assert.Equal("REINDEX TABLE \"no\"\"tes\"", Postgres.RenderReindex(Fixtures.Table("no\"tes"), null));
    }

    [Fact(DisplayName = "PostgreSQL leaves the checkpoint and the integrity check to the port's defaults: its capability is None")]
    public void Postgres_refuses_by_default()
    {
        Assert.Throws<NotSupportedException>(() => Postgres.RenderCheckpoint());
        Assert.Throws<NotSupportedException>(() => Postgres.RenderIntegrityCheck(1));
    }
}
