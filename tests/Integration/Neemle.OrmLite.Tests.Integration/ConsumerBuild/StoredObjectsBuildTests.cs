namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-288 as a package consumer meets it: a real `dotnet build` of the packed library reports ORMLITE016 at a
// DropFunction call when the SQLite package's manifest holds StoredFunction=None (and not at DropTrigger), builds clean
// against the PostgreSQL package, and the packed generator reads both drops as operations with no inverse (ORMLITE017).
public sealed class StoredObjectsBuildTests
{
    private const string Header = "using Neemle.OrmLite.Nodes;\n";

    private const string Calls = """
        public static class Migrations
        {
            public static void Run(MigrationBuilder b)
            {
                b.DropTrigger("t", "g");
                /*@*/b.DropFunction("f");
            }
        }
        """;

    private static string Migration(string reversibility) => Header + $$"""
        [Migration("0001_drops", Reversibility.{{reversibility}})]
        public sealed class Drops : Migration
        {
            public override void Up(MigrationBuilder b) => b.CreateTable("t", t => t.Column("id", ColumnType.Uuid)).DropTrigger("t", "g");
        }
        """;

    [SkippableFact(DisplayName = "DropFunction is ORMLITE016 at the call in a consumer of the SQLite package and DropTrigger is not")]
    public void A_sqlite_consumer_is_refused_at_the_function_drop()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        ConsumerBuild.Build(Header + Calls, null, "Sqlite").AssertRefused("ORMLITE016", "'MigrationBuilder.DropFunction' needs the StoredFunction capability");
    }

    [SkippableFact(DisplayName = "both drops build clean in a consumer of the PostgreSQL package")]
    public void A_postgres_consumer_builds_clean()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.Build(Header + Calls, null, "Postgres");

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.Empty(result.Errors);
        Assert.True(result.AssemblyWritten, "the consumer build wrote no assembly:\n" + result.Output);
    }

    [SkippableFact(DisplayName = "a Reversible migration holding DropTrigger raises ORMLITE017 naming it, and an Irreversible one does not")]
    public void The_reversibility_audit_names_the_drop()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var reversible = ConsumerBuild.Build(Migration("Reversible").Replace("public sealed class", "/*@*/public sealed class"), null, "Postgres");
        var irreversible = ConsumerBuild.Build(Migration("Irreversible").Replace("public sealed class", "/*@*/public sealed class"), null, "Postgres");

        Assert.Contains("ORMLITE017", reversible.OrmLiteIds);
        Assert.Contains("DropTrigger", reversible.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("ORMLITE017", irreversible.OrmLiteIds);
    }
}
