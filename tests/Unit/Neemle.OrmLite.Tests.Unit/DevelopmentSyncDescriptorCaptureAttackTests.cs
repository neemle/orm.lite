// §803 reviewer test of ORML-118 (FULL, round 2), admitted as written; the only edits are this header.
// Witness: R2-F3: the copied model of a valid foreign key model lost the composite key order and the discriminator, so
//   Preview threw ForeignKeyDeclarationException instead of classifying it.
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class DevelopmentSyncDescriptorCaptureAttackTests
{
    [Theory]
    [InlineData("composite")]
    [InlineData("discriminator")]
    public async Task Capture_does_not_invalidate_a_valid_fk_model(string shape)
    {
        var parent = EntityDescriptor.Of("Parent", "capture_parents", true)
            .Property("Id", "id", ColumnType.Text, false, true);
        var child = EntityDescriptor.Of("Child", "capture_children", true)
            .Property("Id", "id", ColumnType.Text, false, true)
            .Property("ParentId", "parent_id", ColumnType.Text, true, false)
            .ForeignKey(new ForeignKeyDescriptor(
                "fk_capture_parent", "parent_id",
                new ForeignKeyTarget("capture_parents", "id"),
                ReferentialAction.Restrict));

        EntityDescriptor[] entities;
        if (shape == "composite")
        {
            child.Property("Part", "part", ColumnType.Text, false, true)
                .CompositeKey("Part", "Id");
            entities = [parent, child];
        }
        else
        {
            parent.Discriminator("kind", null);
            var variant = EntityDescriptor.Of(
                    "SpecialParent", "capture_parents", false)
                .Property("Id", "id", ColumnType.Text, false, true)
                .Discriminator("kind", "special");
            entities = [parent, child, variant];
        }

        var model = OrmSchema.Of("attack_capture", entities);
        Assert.NotEmpty(model.Baseline());

        var database = new ScriptedSchemaProvider();
        database.Model.AddRange(model.Entities);
        await using var source = database.Source();
        await using var db = new OrmContext(source, database);

        var report = await DevelopmentSchemaSync.PreviewAsync(db, model);

        Assert.Equal(SchemaDiffStatus.ManualRequired, report.Status);
        Assert.Empty(source.Executed);
    }
}
