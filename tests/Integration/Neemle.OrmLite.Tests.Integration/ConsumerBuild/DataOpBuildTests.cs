namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-284 as a package consumer meets it: a project that references both shipped providers and writes UpdateData and the
// predicate DeleteData builds with the packed library, the capability analyzer reports nothing (neither op has a capability
// of its own), and the packed generator reads both as lossy operations: a Reversible migration that holds one raises
// ORMLITE017 naming it, an Irreversible one does not. A call without a filter does not compile.
public sealed class DataOpBuildTests
{
    private const string Header = "using Neemle.OrmLite; using Neemle.OrmLite.Nodes;\n";

    private const string Calls = """
        public static class Migrations
        {
            public static void Run(MigrationBuilder b)
            {
                b.UpdateData("t", [ColumnAssignment.Set("a", ColumnValue.Integer(1))], ColumnPredicate.Always());
                b.DeleteDataWhere("t", ColumnPredicate.IsNull(ColumnValue.Column("a")));
                b.DeleteData("t", "a", 1, 2);
            }
        }
        """;

    private static string Migration(string reversibility, string body) => Header + $$"""
        [Migration("0001_backfill", Reversibility.{{reversibility}})]
        public sealed class Backfill : Migration
        {
            public override void Up(MigrationBuilder b) => b{{body}};
        }
        """;

    [SkippableFact(DisplayName = "UpdateData and both DeleteData forms build in a real consumer build against both providers, and the analyzer reports nothing")]
    public void The_new_members_build_against_both_providers()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.Build(Header + Calls, null, "Sqlite", "Postgres");

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.Empty(result.Errors);
        Assert.Empty(result.OrmLiteIds);
        Assert.True(result.AssemblyWritten, "the consumer build wrote no assembly:\n" + result.Output);
    }

    [SkippableFact(DisplayName = "a Reversible migration holding UpdateData or a predicate DeleteData raises ORMLITE017 naming it, and an Irreversible one does not")]
    public void The_reversibility_audit_names_both_ops()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        const string Update = ".UpdateData(\"t\", [ColumnAssignment.Set(\"a\", ColumnValue.Integer(1))], ColumnPredicate.Always())";
        const string Delete = ".DeleteDataWhere(\"t\", ColumnPredicate.Always())";

        var update = ConsumerBuild.Build(Migration("Reversible", Update).Replace("public sealed class", "/*@*/public sealed class"), null, "Postgres");
        var delete = ConsumerBuild.Build(Migration("Reversible", Delete).Replace("public sealed class", "/*@*/public sealed class"), null, "Postgres");
        var irreversible = ConsumerBuild.Build(Migration("Irreversible", Update + Delete).Replace("public sealed class", "/*@*/public sealed class"), null, "Postgres");

        Assert.Contains("ORMLITE017", update.OrmLiteIds);
        Assert.Contains("UpdateData", update.Output, StringComparison.Ordinal);
        Assert.Contains("ORMLITE017", delete.OrmLiteIds);
        Assert.Contains("DeleteDataWhere", delete.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("ORMLITE017", irreversible.OrmLiteIds);
    }

    [SkippableFact(DisplayName = "an UpdateData or a predicate DeleteData with no filter does not compile in a consumer build")]
    public void A_forgotten_filter_cannot_compile()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        const string Forgotten = """
            public static class Migrations
            {
                public static void Run(MigrationBuilder b)
                {
                    b.UpdateData("t", [ColumnAssignment.Set("a", ColumnValue.Integer(1))]);
                    b.DeleteDataWhere("t");
                }
            }
            """;

        var result = ConsumerBuild.Build(Header + Forgotten, null, "Postgres");

        Assert.NotEqual(0, result.ExitCode);
        Assert.False(result.AssemblyWritten, "a call with no filter built:\n" + result.Output);
        Assert.Contains("UpdateData", result.Output, StringComparison.Ordinal);
    }
}
