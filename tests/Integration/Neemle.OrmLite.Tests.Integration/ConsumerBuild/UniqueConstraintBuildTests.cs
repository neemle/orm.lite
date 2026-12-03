namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-286 as a package consumer meets it: a project that references both shipped providers and writes PrimaryKey and Unique
// inside CreateTable and AddUniqueConstraint (list and single column, plain and guarded) builds with the packed library, and the
// capability analyzer, which reads the manifests of both providers (each holds AlterConstraint and CatalogGuard), reports nothing.
// A provider that lacks AlterConstraint or CatalogGuard does not ship, so the diagnostic is the Unit tier's, over a manifest the
// test writes.
public sealed class UniqueConstraintBuildTests
{
    private const string Fixture = """
        using Neemle.OrmLite.Nodes;

        public static class Migrations
        {
            public static void /*@*/Run(MigrationBuilder b)
            {
                string[] columns = { "a", "b" };
                b.CreateTable("t", t => t
                    .Column("a", ColumnType.Int32, nullable: false)
                    .Column("b", ColumnType.Int32, nullable: false)
                    .PrimaryKey("a", "b")
                    .Unique("uq_ab", "b", "a"));
                b.AddUniqueConstraint("t", "uq_a", "a");
                b.AddUniqueConstraint("t", "uq_a", "a", ifNotExists: true);
                b.AddUniqueConstraint("t", "uq_ab", columns);
                b.AddUniqueConstraint("t", "uq_ab", columns, true);
                b.AddUniqueConstraint("t", "uq_ab", new[] { "a", "b" }, ifNotExists: false);
            }
        }
        """;

    [SkippableFact(DisplayName = "PrimaryKey, Unique and both AddUniqueConstraint members build in a real consumer build against both providers, and the analyzer reports nothing")]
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
