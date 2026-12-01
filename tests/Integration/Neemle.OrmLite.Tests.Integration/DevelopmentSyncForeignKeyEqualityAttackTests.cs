// §803 reviewer test of ORML-118 (FULL, round 2), admitted as written; the only edits are this header, the Skip
//   constant and its use (a Skip.If at the top of the test: a SkippableTheory ignores a Skip on one InlineData row).
// HELD (§803.8): ORML-359 owes the comparison of foreign keys; the two removed-declaration cases are skipped, the two
//   unchanged cases run. The test is allow-listed in tests/integration-allowlist.txt and must pass in all four cases
//   when ORML-359 lands.
// Witness: R2-F4 and R2-F5: an unchanged foreign key model reported ManualRequired instead of NoOp (admitted cases);
//   removing only the key declaration reports NoOp (held cases).
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

public sealed class DevelopmentSyncForeignKeyEqualityAttackTests
{
    private const string Held =
        "HELD (§803.8): ORML-359 owes the comparison of foreign keys (a removed declaration is not seen).";

    [SkippableTheory]
    [InlineData("sqlite", false)]
    [InlineData("postgres", false)]
    [InlineData("sqlite", true)]
    [InlineData("postgres", true)]
    public async Task Constraint_equality_distinguishes_unchanged_from_removed(
        string provider, bool removeDeclaration)
    {
        Skip.If(removeDeclaration, Held);
        await using var scratch = await Scratch.OpenAsync(provider);
        await scratch.Db.MigrateAsync(Model(true).Contributions());
        var history = await scratch.ScalarAsync(
            "SELECT count(*) FROM schema_migrations");
        var target = Model(!removeDeclaration);

        var preview = await DevelopmentSchemaSync.PreviewAsync(
            scratch.Db, target);

        Assert.Equal(
            removeDeclaration
                ? SchemaDiffStatus.ManualRequired
                : SchemaDiffStatus.NoOp,
            preview.Status);

        if (removeDeclaration)
        {
            await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() =>
                DevelopmentSchemaSync.ApplyAsync(scratch.Db, target));
        }
        else
        {
            Assert.Empty(preview.Changes);
            Assert.Equal(SchemaDiffStatus.NoOp,
                (await DevelopmentSchemaSync.ApplyAsync(
                    scratch.Db, target)).Status);
        }

        Assert.Equal(history, await scratch.ScalarAsync(
            "SELECT count(*) FROM schema_migrations"));
    }

    private static OrmSchema Model(bool foreignKey)
    {
        var parent = EntityDescriptor.Of("Parent", "eq_parents", true)
            .Property("Id", "id", ColumnType.Text, false, true);
        var child = EntityDescriptor.Of("Child", "eq_children", true)
            .Property("Id", "id", ColumnType.Text, false, true)
            .Property("ParentId", "parent_id", ColumnType.Text, true, false);

        if (foreignKey)
        {
            child.ForeignKey(new ForeignKeyDescriptor(
                "fk_eq_parent", "parent_id",
                new ForeignKeyTarget("eq_parents", "id"),
                ReferentialAction.Restrict));
        }

        return OrmSchema.Of("attack_fk_equality", parent, child);
    }
}
