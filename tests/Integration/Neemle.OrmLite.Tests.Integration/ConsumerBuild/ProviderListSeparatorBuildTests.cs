namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// Provenance (ORML-361, QA delta): the compiler reads the list of OrmLiteProviders from the editorconfig file the build
// writes, and cuts a line at ';' as a comment, so a list written with ';' (the documented example of
// build-properties.md, and the list the package's own target makes from the provider packages) was checked for its
// first provider only: with "sqlite;postgres" a member that only PostgreSQL refuses raised no ORMLITE016, with ',' or a
// space it did. The build is the real one (the packed library, both provider packages); the member is a constant
// Number order of JsonKeyOf, which needs TypedJsonKeyIndex, a capability that PostgreSQL lacks and SQLite has.
public sealed class ProviderListSeparatorBuildTests
{
    private const string Source = """
        public static class Use
        {
            public static void Run(MigrationBuilder b) =>
                b.CreateIndex("i", "t", /*@*/IndexTerm.JsonKeyOf("d", "k", JsonValueOrder.Number));
        }
        """;

    private const string Refusal =
        "'IndexTerm.JsonKeyOf' needs the TypedJsonKeyIndex capability; provider 'postgres' does not support it";

    [SkippableTheory(DisplayName = "every provider of a list is checked, whatever separator the list is written with")]
    [InlineData("sqlite;postgres")]
    [InlineData("postgres;sqlite")]
    [InlineData("sqlite;postgres;")]
    [InlineData("sqlite; postgres")]
    [InlineData("sqlite,postgres")]
    [InlineData("sqlite postgres")]
    public void Every_provider_of_the_list_is_checked(string list)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var setup = new ConsumerBuild.Setup("<OrmLiteProviders>" + list + "</OrmLiteProviders>");

        ConsumerBuild.BuildWith(setup, Source, null, "Sqlite", "Postgres").AssertRefused("ORMLITE016", Refusal);
    }

    [SkippableFact(DisplayName = "the list the package makes from the provider packages is checked for each provider")]
    public void The_list_the_package_makes_is_checked_for_each_provider()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        ConsumerBuild.Build(Source, null, "Sqlite", "Postgres").AssertRefused("ORMLITE016", Refusal);
    }

    // A value with an escape is left as the project wrote it: the normalization must not turn %250A into a line that
    // sets another build property in the editorconfig file (an invalid default tenant would be reported as ORMLITE014).
    [SkippableFact(DisplayName = "a list with an escape is not rewritten and adds no line to the editorconfig file")]
    public void A_list_with_an_escape_adds_no_line()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        const string List = "sqlite;postgres%250Abuild_property.OrmLiteDefaultTenant%20=%201bad";
        var setup = new ConsumerBuild.Setup("<OrmLiteProviders>" + List + "</OrmLiteProviders>");

        var result = ConsumerBuild.BuildWith(setup, "public static class Use { }", null, "Sqlite", "Postgres");

        Assert.DoesNotContain("ORMLITE014", result.OrmLiteIds);
    }
}
