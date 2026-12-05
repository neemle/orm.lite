using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-358 (F1 D4): the baseline-absent route of the development sync runs the contributions of the MANAGED tables
// only. A model that also maps an unmanaged table with soft deletion (a foreign table the sync does not own) must
// get no row-history version, no history table and no trigger from it. On a scripted database, no engine.
public sealed class DevelopmentSyncBaselineScopeTests
{
    private const string Token = "unit_scope";

    private static EntityDescriptor Managed() => EntityDescriptor.Of("NewRow", "new_rows", true)
        .Property("Id", "id", ColumnType.Int32, false, true);

    private static EntityDescriptor Foreign() => EntityDescriptor.Of("ForeignRow", "foreign_rows", false)
        .Property("Id", "id", ColumnType.Text, false, true)
        .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
        .SoftDelete("DeletedAt", "deleted_at", "foreign_history");

    private static (OrmContext Db, ScriptedSchemaProvider Database, RecordingDataSource Source) Open(OrmSchema model)
    {
        var database = new ScriptedSchemaProvider();
        database.Model.AddRange(model.Entities.Where(e => e.Managed));
        var source = database.Source();
        return (new OrmContext(source, database), database, source);
    }

    [Fact(DisplayName =
        "ORML-358 the baseline route creates the managed table and records no row-history version for " +
        "an unmanaged soft-delete table")]
    public async Task An_unmanaged_soft_delete_table_gets_no_history()
    {
        var model = OrmSchema.Of(Token, Managed(), Foreign());
        var (db, database, source) = Open(model);

        var preview = await DevelopmentSchemaSync.PreviewAsync(db, model);
        await DevelopmentSchemaSync.ApplyAsync(db, model);

        var created = Assert.Single(preview.Changes);
        Assert.Equal((SchemaDiffChangeKind.CreateTable, "new_rows"), (created.Kind, created.Object.Table));
        Assert.Contains(database.Tables, t => t.Table == "new_rows");
        Assert.Contains(OrmSchema.BaselinePrefix + Token, database.Applied);
        Assert.DoesNotContain(database.Applied,
            v => v.StartsWith(RowHistoryDdl.VersionPrefix, StringComparison.Ordinal));
        Assert.DoesNotContain(source.Executed, sql => sql.Contains("row_history", StringComparison.OrdinalIgnoreCase)
            || sql.Contains("TRIGGER", StringComparison.OrdinalIgnoreCase)
            || sql.Contains("foreign_rows", StringComparison.Ordinal));
    }

    [Fact(DisplayName =
        "ORML-358 a managed soft-delete table is refused before the route runs (an effect the diff " +
        "cannot verify)")]
    public async Task A_managed_soft_delete_table_is_refused_not_half_applied()
    {
        var managed = EntityDescriptor.Of("Doc", "docs", true)
            .Property("Id", "id", ColumnType.Text, false, true)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .SoftDelete("DeletedAt", "deleted_at", "docs_history");
        var model = OrmSchema.Of(Token, managed);
        var (db, database, _) = Open(model);

        var preview = await DevelopmentSchemaSync.PreviewAsync(db, model);

        Assert.Equal(SchemaDiffStatus.ManualRequired, preview.Status);
        Assert.Empty(database.Applied);
    }
}
