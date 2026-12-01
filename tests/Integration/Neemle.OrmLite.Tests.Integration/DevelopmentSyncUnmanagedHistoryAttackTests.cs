// §803 reviewer test of ORML-118 (FULL, round 2), admitted as written; the only edits are this header, the Skip
//   constant and its use.
// HELD (§803.8): ORML-358 owes a baseline route that leaves an unmanaged table alone. The test is allow-listed in
//   tests/integration-allowlist.txt and must pass when ORML-358 lands.
// Witness: R2-F1: the baseline-absent route installed row-history triggers on an existing unmanaged soft-delete table
//   (2 triggers).
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

public sealed class DevelopmentSyncUnmanagedHistoryAttackTests
{
    private const string Held = "HELD (§803.8): ORML-358 owes a baseline route that leaves an unmanaged table alone.";

    [Fact(Skip = Held)]
    public async Task Sync_does_not_attach_history_to_an_unmanaged_table()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.ExecuteAsync(
            "CREATE TABLE foreign_rows " +
            "(id text NOT NULL PRIMARY KEY, deleted_at text, note text);");
        await scratch.ExecuteAsync(
            "INSERT INTO foreign_rows(id, note) VALUES ('foreign', 'kept');");

        var managed = EntityDescriptor.Of("NewRow", "new_rows", true)
            .Property("Id", "id", ColumnType.Int32, false, true);
        var foreign = EntityDescriptor.Of("ForeignRow", "foreign_rows", false)
            .Property("Id", "id", ColumnType.Text, false, true)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .Property("Note", "note", ColumnType.Text, true, false)
            .SoftDelete("DeletedAt", "deleted_at", "foreign_history");

        var model = OrmSchema.Of("attack_unmanaged_history", managed, foreign);
        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, model);
        var change = Assert.Single(preview.Changes);
        Assert.Equal(SchemaDiffChangeKind.CreateTable, change.Kind);
        Assert.Equal("new_rows", change.Object.Table);

        var failure = await Record.ExceptionAsync(() =>
            DevelopmentSchemaSync.ApplyAsync(scratch.Db, model));

        Assert.Equal("0", await scratch.ScalarAsync(
            "SELECT count(*) FROM sqlite_schema " +
            "WHERE type = 'trigger' AND tbl_name = 'foreign_rows'"));
        Assert.Equal("kept", await scratch.ScalarAsync(
            "SELECT note FROM foreign_rows WHERE id = 'foreign'"));

        // Either ignore unmanaged effects or refuse them before mutation.
        Assert.True(failure is null
            or DevelopmentSchemaSyncException
            or SchemaDiffException);
    }
}
