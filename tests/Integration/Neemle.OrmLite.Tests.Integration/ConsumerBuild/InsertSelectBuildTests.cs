namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-285 as a package consumer meets it: a project that references both shipped providers and writes InsertSelect with a
// SelectSource, the qualified column and the generated uuid builds with the packed library and the capability analyzer reports
// nothing (both providers hold GeneratedUuid and Upsert), the packed generator reads InsertSelect as an operation with no derived
// inverse (a Reversible migration that holds one raises ORMLITE017 naming it, an Irreversible one does not), and a source with
// no alias, which would let a table go unnamed, does not compile.
public sealed class InsertSelectBuildTests
{
    private const string Header = "using Neemle.OrmLite; using Neemle.OrmLite.Nodes;\n";

    private const string Calls = """
        public static class Migrations
        {
            public static void Run(MigrationBuilder b)
            {
                b.InsertSelect(
                    "tgt", ["id", "name", "uid"],
                    SelectSource.From("src", "s")
                        .LeftJoin("oth", "o", ColumnPredicate.Equal(ColumnValue.Column("o", "src_id"), ColumnValue.Column("s", "id")))
                        .Select(ColumnValue.Column("s", "id"), ColumnValue.Lower(ColumnValue.Column("s", "name")), ColumnValue.NewUuid())
                        .Where(ColumnPredicate.IsNotNull(ColumnValue.Column("s", "name")))
                        .Distinct(),
                    ["id"]);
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

    [SkippableFact(DisplayName = "InsertSelect, SelectSource, the qualified column and NewUuid build in a real consumer build against both providers, and the analyzer reports nothing")]
    public void The_new_members_build_against_both_providers()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.Build(Header + Calls, null, "Sqlite", "Postgres");

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.Empty(result.Errors);
        Assert.Empty(result.OrmLiteIds);
        Assert.True(result.AssemblyWritten, "the consumer build wrote no assembly:\n" + result.Output);
    }

    [SkippableFact(DisplayName = "a Reversible migration holding an InsertSelect raises ORMLITE017 naming it, and an Irreversible one does not")]
    public void The_reversibility_audit_names_the_op()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        const string Insert = ".InsertSelect(\"t\", [\"a\"], SelectSource.From(\"src\", \"s\").Select(ColumnValue.Column(\"s\", \"a\")))";

        var reversible = ConsumerBuild.Build(Migration("Reversible", Insert).Replace("public sealed class", "/*@*/public sealed class"), null, "Postgres");
        var irreversible = ConsumerBuild.Build(Migration("Irreversible", Insert).Replace("public sealed class", "/*@*/public sealed class"), null, "Postgres");

        Assert.Contains("ORMLITE017", reversible.OrmLiteIds);
        Assert.Contains("InsertSelect", reversible.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("ORMLITE017", irreversible.OrmLiteIds);
    }

    [SkippableFact(DisplayName = "a source with no alias does not compile in a consumer build")]
    public void A_source_with_no_alias_cannot_compile()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        const string Forgotten = """
            public static class Migrations
            {
                public static void Run(MigrationBuilder b)
                {
                    b.InsertSelect("t", ["a"], SelectSource.From("src").Select(ColumnValue.Column("a")));
                }
            }
            """;

        var result = ConsumerBuild.Build(Header + Forgotten, null, "Postgres");

        Assert.NotEqual(0, result.ExitCode);
        Assert.False(result.AssemblyWritten, "a source with no alias built:\n" + result.Output);
    }
}
