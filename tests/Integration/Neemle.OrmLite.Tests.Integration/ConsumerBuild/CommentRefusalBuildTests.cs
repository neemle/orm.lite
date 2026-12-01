namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-283 as a package consumer meets it: a project that references the SQLite provider and calls a comment member fails
// the real `dotnet build` of the packed library with ORMLITE016 at each call, and writes no assembly; a project that
// references only PostgreSQL builds (TL ruling f6938f06, section 2b).
public sealed class CommentRefusalBuildTests
{
    private const string Source = """
        using Neemle.OrmLite.Nodes;

        public static class Use
        {
            public static void Table(MigrationBuilder b) => /*@*/b.SetTableComment("docs", "the documents");

            public static void Column(MigrationBuilder b) => /*@*/b.SetColumnComment("docs", "title", null, PriorComment.Absent);
        }
        """;

    [SkippableFact(DisplayName = "a consumer that references the SQLite provider and comments a table and a column fails to build with ORMLITE016 at both calls")]
    public void A_project_naming_sqlite_is_refused()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        ConsumerBuild.Build(Source, providerPackages: "Sqlite").AssertRefused(
            "ORMLITE016",
            "'MigrationBuilder.SetTableComment' needs the ObjectComment capability; provider 'sqlite' does not support it",
            "'MigrationBuilder.SetColumnComment' needs the ObjectComment capability; provider 'sqlite' does not support it");
    }

    [SkippableFact(DisplayName = "a consumer that references only the PostgreSQL provider builds with the same calls and reports no ORMLITE id")]
    public void A_project_naming_only_postgres_builds()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.Build(Source, providerPackages: "Postgres");

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Empty(result.OrmLiteIds);
        Assert.True(result.AssemblyWritten);
    }
}
