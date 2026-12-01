// §803 reviewer test of ORML-118 (FULL, round 2), admitted as written; the only edits are this header.
// Witness: R2-F6: a history row with a seventh digit after the prefix was read as its first six digits and Apply
//   proceeded (expected HistoryMismatch).
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class DevelopmentSyncSequenceBoundaryAttackTests
{
    [Theory]
    [InlineData("0000010_abc")]
    [InlineData("1000000_abc")]
    public async Task Seven_digit_sequences_are_not_truncated(string suffix)
    {
        const string token = "attack_sequence_boundary";
        var deployed = EntityDescriptor.Of("Item", "sequence_items", true)
            .Property("Id", "id", ColumnType.Int32, false, true);
        var desired = EntityDescriptor.Of("Item", "sequence_items", true)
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

        var failure = await Record.ExceptionAsync(() =>
            DevelopmentSchemaSync.ApplyAsync(db, model));

        Assert.Empty(source.Executed);
        var classified = Assert.IsType<SchemaDiffException>(failure);
        Assert.Equal(SchemaDiffError.HistoryMismatch, classified.Error);
    }
}
