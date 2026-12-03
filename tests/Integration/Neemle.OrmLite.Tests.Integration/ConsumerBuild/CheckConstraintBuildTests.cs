namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-281 as a package consumer meets it: a project that references both shipped providers and writes Check and ColumnCheck inside
// CreateTable, AddCheckConstraint (plain and guarded) and DropCheckConstraint builds with the packed library, and the capability
// analyzer, which reads the manifests of both providers (each holds AlterConstraint and CatalogGuard, ExactDecimal and JsonDocument),
// reports nothing. A provider that lacks AlterConstraint or CatalogGuard does not ship, so the diagnostic is the Unit tier's.
public sealed class CheckConstraintBuildTests
{
    private const string Fixture = """
        using Neemle.OrmLite.Nodes;

        public static class Migrations
        {
            public static void /*@*/Run(MigrationBuilder b)
            {
                var positive = ColumnPredicate.Greater(ColumnValue.Column("a"), ColumnValue.Integer(0));
                b.CreateTable("t", t => t
                    .Column("a", ColumnType.Int32)
                    .Column("b", ColumnType.Int32)
                    .ColumnCheck("a", "ck_a", positive)
                    .Check("ck_ab", ColumnPredicate.LessOrEqual(ColumnValue.Column("a"), ColumnValue.Column("b"))));
                b.AddCheckConstraint("t", "ck_b", positive);
                b.AddCheckConstraint("t", "ck_b", positive, ifNotExists: true);
                b.AddCheckConstraint("t", "ck_b", positive, true);
                b.AddCheckConstraint("t", "ck_b", positive, ifNotExists: false);
                b.DropCheckConstraint("t", "ck_b");
                b.DropCheckConstraint("t", "ck_b", ifExists: true);
            }
        }
        """;

    [SkippableFact(DisplayName = "Check, ColumnCheck, AddCheckConstraint and DropCheckConstraint build in a real consumer build against both providers, and the analyzer reports nothing")]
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
