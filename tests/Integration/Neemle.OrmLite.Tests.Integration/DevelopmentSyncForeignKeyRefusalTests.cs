// §803 reviewer test of ORML-118 (FULL, round 1), admitted as written; the only edits are this header.
// Witness: F2: a nullable column with a foreign key on an existing table was applied as plain additive and the foreign key was dropped (expected ManualRequired).
using System.Data.Common;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

public sealed class DevelopmentSyncForeignKeyRefusalTests
{
    [SkippableTheory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_nullable_column_with_a_foreign_key_is_not_plain_additive(
        string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        await scratch.Db.MigrateAsync(Model(false).Contributions());
        await scratch.ExecuteAsync(
            "INSERT INTO attack_children(id) VALUES ('kept')");

        var failure = await Record.ExceptionAsync(() =>
            DevelopmentSchemaSync.ApplyAsync(scratch.Db, Model(true)));

        var refusal = Assert.IsType<DevelopmentSchemaSyncException>(failure);
        Assert.Equal(SchemaDiffStatus.ManualRequired, refusal.Report.Status);
        Assert.Equal("kept",
            await scratch.ScalarAsync("SELECT id FROM attack_children"));
        Assert.Equal("0", await scratch.ScalarAsync(
            "SELECT count(*) FROM schema_migrations " +
            "WHERE version LIKE '9800_development_sync_%'"));
        await Assert.ThrowsAnyAsync<DbException>(() =>
            scratch.ScalarAsync("SELECT parent_id FROM attack_children"));
    }

    private static OrmSchema Model(bool relationship)
    {
        var parent = EntityDescriptor.Of("Parent", "attack_parents", true)
            .Property("Id", "id", ColumnType.Text, false, true);
        var child = EntityDescriptor.Of("Child", "attack_children", true)
            .Property("Id", "id", ColumnType.Text, false, true);

        if (relationship)
        {
            child.Property("ParentId", "parent_id",
                ColumnType.Text, true, false);
            child.ForeignKey(new ForeignKeyDescriptor(
                "fk_attack_child_parent",
                "parent_id",
                new ForeignKeyTarget("attack_parents", "id"),
                ReferentialAction.Restrict));
        }

        return OrmSchema.Of("attack_fk", parent, child);
    }
}
