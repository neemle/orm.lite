// §803 reviewer test of ORML-118 (FULL, round 1), admitted as written; the only edits are this header.
// Witness: F4: a malformed 9800_development_sync_ history row raised ArgumentOutOfRangeException or FormatException instead of SchemaDiffException(HistoryMismatch).
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class DevelopmentSyncMalformedHistoryTests
{
    [Theory]
    [InlineData("")]
    [InlineData("broken")]
    public async Task Malformed_sync_history_has_a_classified_failure(string suffix)
    {
        const string token = "attack_history";
        var deployed = EntityDescriptor.Of("Item", "history_items", true)
            .Property("Id", "id", ColumnType.Int32, false, true);
        var desired = EntityDescriptor.Of("Item", "history_items", true)
            .Property("Id", "id", ColumnType.Int32, false, true)
            .Property("Note", "note", ColumnType.Text, true, false);
        var model = OrmSchema.Of(token, desired);

        var database = new ScriptedSchemaProvider();
        database.Tables.Add(deployed);
        database.Model.Add(desired);
        database.Applied.Add(OrmSchema.BaselinePrefix + token);
        database.Applied.Add(DevelopmentSchemaSync.VersionPrefix + suffix);

        await using var source = database.Source();
        await using var db = new OrmContext(source, database);

        var preview = await DevelopmentSchemaSync.PreviewAsync(db, model);
        Assert.Equal(SchemaDiffStatus.Changes, preview.Status);

        var failure = await Record.ExceptionAsync(() =>
            DevelopmentSchemaSync.ApplyAsync(db, model));

        Assert.Empty(source.Executed);
        var classified = Assert.IsType<SchemaDiffException>(failure);
        Assert.Equal(SchemaDiffError.HistoryMismatch, classified.Error);
    }
}
