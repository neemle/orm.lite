using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-358 (F1 I4), the PostgreSQL sibling of DevelopmentSyncUnmanagedHistoryAttackTests: the baseline-absent route
// creates the managed table and installs no row-history trigger, and no row-history table, for an existing unmanaged
// soft-delete table.
public sealed class DevelopmentSyncUnmanagedTriggerTests
{
    [SkippableFact(DisplayName =
        "ORML-358 PostgreSQL: the sync attaches no trigger and no history table to an unmanaged " +
        "soft-delete table")]
    public async Task An_unmanaged_table_gets_no_trigger()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.ExecuteAsync(
            "CREATE TABLE foreign_rows (id text NOT NULL PRIMARY " +
            "KEY, deleted_at timestamptz, note text)");
        await scratch.ExecuteAsync("INSERT INTO foreign_rows(id, note) VALUES ('foreign', 'kept')");
        var managed = EntityDescriptor.Of("NewRow", "new_rows", true)
            .Property("Id", "id", ColumnType.Int32, false, true);
        var foreign = EntityDescriptor.Of("ForeignRow", "foreign_rows", false)
            .Property("Id", "id", ColumnType.Text, false, true)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .Property("Note", "note", ColumnType.Text, true, false)
            .SoftDelete("DeletedAt", "deleted_at", "foreign_history");
        var model = OrmSchema.Of("unmanaged_trigger", managed, foreign);

        var applied = await DevelopmentSchemaSync.ApplyAsync(scratch.Db, model);

        Assert.Equal(SchemaDiffStatus.Changes, applied.Status);
        Assert.Equal("new_rows", await scratch.ScalarAsync("SELECT relname FROM pg_class WHERE relname = 'new_rows'"));
        Assert.Equal("0", await scratch.ScalarAsync(
            "SELECT count(*) FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid "
            + "WHERE c.relname = 'foreign_rows' AND NOT t.tgisinternal"));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM pg_class WHERE relname = 'row_history'"));
        Assert.Equal("kept", await scratch.ScalarAsync("SELECT note FROM foreign_rows WHERE id = 'foreign'"));
    }
}
