namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-277 as a package consumer meets it: a project that references both shipped providers and writes the guarded add and
// the two drops builds with the packed library, whichever shape the call takes, and the capability analyzer, which reads the
// manifests of both providers (each holds AlterConstraint and CatalogGuard), reports nothing. A provider that lacks
// CatalogGuard does not ship, so the diagnostic for the guarded add is the Unit tier's, over a manifest the test writes.
public sealed class ConstraintGuardBuildTests
{
    private const string Fixture = """
        using Neemle.OrmLite.Nodes;

        public static class Migrations
        {
            public static void /*@*/Run(MigrationBuilder b)
            {
                string[] columns = { "a", "b" };
                b.AddForeignKeyWithActions("fk", "t", "a", "o", "id", ifNotExists: true);
                b.AddForeignKeyWithActions(
                    "fk", "t", "a", "o", "id", ReferentialAction.Cascade, ReferentialAction.SetNull, true);
                b.AddCompositeForeignKey("fk", "t", columns, "o", columns, ifNotExists: true);
                b.AddForeignKey("fk", "t", "a", "o", "id");
                b.DropForeignKey("fk", "t");
                b.DropForeignKeyGuarded("fk", "t", true);
                b.DropConstraint("t", "uq", ifExists: true);
            }
        }
        """;

    [SkippableFact(DisplayName = "the guarded add and both drops build in a real consumer build against both providers, and the analyzer reports nothing")]
    public void The_new_members_build_against_both_providers()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.Build(Fixture, null, "Sqlite", "Postgres");

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.Empty(result.Errors);
        Assert.Empty(result.OrmLiteIds);
        Assert.True(result.AssemblyWritten, "the consumer build wrote no assembly:\n" + result.Output);
    }
}
