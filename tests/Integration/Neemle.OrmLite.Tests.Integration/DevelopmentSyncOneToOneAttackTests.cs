// §803 reviewer test of ORML-118 (FULL, round 2), admitted as written; the only edits are this header, the Skip
//   constant and its use.
// HELD (§803.8): ORML-357 owes the refusal of a one-to-one column on an existing table (the owner deferred it,
//   2026-12-01). The test is allow-listed in tests/integration-allowlist.txt and must pass when ORML-357 lands.
// Witness: R2-F2: a nullable one-to-one column on an existing table was applied as plain additive, without its foreign
//   key and unique index (expected ManualRequired).
using System.Data.Common;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

public sealed class DevelopmentSyncOneToOneAttackTests
{
    private const string Held = "HELD (§803.8): ORML-357 owes the refusal of a one-to-one column on an existing table.";

    [SkippableTheory(Skip = Held)]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_one_to_one_column_is_not_applied_without_its_constraints(
        string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        await scratch.Db.MigrateAsync(Model(false).Contributions());
        await scratch.ExecuteAsync(
            "INSERT INTO oto_children(id) VALUES ('kept')");

        var history = await scratch.ScalarAsync(
            "SELECT count(*) FROM schema_migrations");

        var failure = await Record.ExceptionAsync(() =>
            DevelopmentSchemaSync.ApplyAsync(scratch.Db, Model(true)));

        var refusal = Assert.IsType<DevelopmentSchemaSyncException>(failure);
        Assert.Equal(SchemaDiffStatus.ManualRequired, refusal.Report.Status);
        Assert.Equal(history, await scratch.ScalarAsync(
            "SELECT count(*) FROM schema_migrations"));
        Assert.Equal("kept", await scratch.ScalarAsync(
            "SELECT id FROM oto_children"));
        await Assert.ThrowsAnyAsync<DbException>(() =>
            scratch.ScalarAsync("SELECT parent_id FROM oto_children"));
    }

    private static OrmSchema Model(bool relationship)
    {
        var parent = EntityDescriptor.Of("Parent", "oto_parents", true)
            .Property("Id", "id", ColumnType.Text, false, true);
        var child = EntityDescriptor.Of("Child", "oto_children", true)
            .Property("Id", "id", ColumnType.Text, false, true);

        if (relationship)
        {
            child.Property("ParentId", "parent_id",
                ColumnType.Text, true, false);
            child.OneToOne(new OneToOneDescriptor(
                new OneToOneOwner("Child", "ParentId", "parent_id"),
                new OneToOneTarget("Parent", "id", "Parent", "Child"),
                new OneToOneConstraints(
                    "fk_oto_child_parent",
                    "uq_oto_child_parent",
                    ReferentialAction.Restrict)));
        }

        return OrmSchema.Of("attack_one_to_one", parent, child);
    }
}
