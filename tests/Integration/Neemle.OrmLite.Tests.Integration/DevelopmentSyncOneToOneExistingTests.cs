using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-357 (F1 D1), the documented limitation: a table that owns a declared one-to-one is ManualRequired even when its
// database already has both the foreign key and the unique index, because the unique index cannot be observed. The same
// refusal as for a declared index; the sync never reports NoOp for an effect it cannot verify.
public sealed class DevelopmentSyncOneToOneExistingTests
{
    [SkippableTheory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_database_that_already_has_the_one_to_one_is_still_manual_required(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        var model = Model();
        await scratch.Db.MigrateAsync(model.Contributions());
        var history = await scratch.ScalarAsync("SELECT count(*) FROM schema_migrations");

        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, model);
        var refusal = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(
            () => DevelopmentSchemaSync.ApplyAsync(scratch.Db, model));

        Assert.Equal(SchemaDiffStatus.ManualRequired, preview.Status);
        var change = Assert.Single(preview.Changes);
        Assert.Equal(("oto_existing_children", "unsupported-declared-effects"), (change.Object.Table, change.Category));
        Assert.Equal(SchemaDiffStatus.ManualRequired, refusal.Report.Status);
        Assert.Equal(history, await scratch.ScalarAsync("SELECT count(*) FROM schema_migrations"));
    }

    private static OrmSchema Model()
    {
        var parent = EntityDescriptor.Of("Parent", "oto_existing_parents", true)
            .Property("Id", "id", ColumnType.Text, false, true);
        var child = EntityDescriptor.Of("Child", "oto_existing_children", true)
            .Property("Id", "id", ColumnType.Text, false, true)
            .Property("ParentId", "parent_id", ColumnType.Text, true, false)
            .OneToOne(new OneToOneDescriptor(new OneToOneOwner("Child", "ParentId", "parent_id"),
                new OneToOneTarget("Parent", "id", "Parent", "Child"),
                new OneToOneConstraints("fk_oto_existing_parent", "uq_oto_existing_parent",
                    ReferentialAction.Restrict)));
        return OrmSchema.Of("existing_one_to_one", parent, child);
    }
}
