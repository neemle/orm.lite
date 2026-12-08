namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-403 (design D7) as a package consumer meets it: a project that references the SQLite provider, whose manifest
// holds MaterializedView=None, fails the real `dotnet build` of the packed library with ORMLITE016 naming
// MaterializedView at a CreateView call that is written with Materialized = true or built with Query.AsView of a view
// type declared [View(Materialized = true)], and writes no assembly; a project that references only PostgreSQL builds
// the same calls. A definition the build cannot read (held in a variable) is the run-time refusal's, not the build's.
public sealed class MaterializedViewBuildTests
{
    private const string Literal = """
        using Neemle.OrmLite.Nodes;

        public static class Use
        {
            public static void Create(MigrationBuilder b) =>
                /*@*/b.CreateView(new ViewDefinition("v", null!) { Materialized = true });
        }
        """;

    private const string Built = """
        using Neemle.OrmLite.Nodes;

        [Table("src")]
        public sealed class Src
        {
            [Key] public int Id { get; set; }
        }

        [View("mv", Materialized = true)]
        public sealed class MatView
        {
            public int Id { get; set; }
        }

        public static class Use
        {
            public static void Create(MigrationBuilder b) =>
                /*@*/b.CreateView(b.From<Src>().AsView<MatView>(c => c.Column(v => v.Id, s => s.Id)));
        }
        """;

    private const string Held = """
        using Neemle.OrmLite.Nodes;

        public static class Use
        {
            public static void Create(MigrationBuilder b)
            {
                var definition = new ViewDefinition("v", null!) { Materialized = true };
                b.CreateView(definition);
            }
        }
        """;

    private const string Fragment =
        "'MigrationBuilder.CreateView' needs the MaterializedView capability; provider 'sqlite' does not support it";

    [SkippableFact(DisplayName = "a consumer of the SQLite package that creates a view with Materialized = true fails "
        + "to build with ORMLITE016 naming MaterializedView")]
    public void A_literal_materialized_view_is_refused_for_sqlite()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        ConsumerBuild.Build(Literal, providerPackages: "Sqlite").AssertRefused("ORMLITE016", Fragment);
    }

    [SkippableFact(DisplayName = "a consumer of the SQLite package that creates the view of a [View(Materialized = "
        + "true)] type with Query.AsView fails to build with ORMLITE016 naming MaterializedView")]
    public void An_AsView_of_a_materialized_type_is_refused_for_sqlite()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        ConsumerBuild.Build(Built, providerPackages: "Sqlite").AssertRefused("ORMLITE016", Fragment);
    }

    [SkippableFact(DisplayName = "a consumer of the PostgreSQL package builds the same calls and reports "
        + "no ORMLITE id")]
    public void A_postgres_consumer_builds_clean()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        foreach (var source in new[] { Literal, Built })
        {
            var result = ConsumerBuild.Build(source, providerPackages: "Postgres");

            Assert.True(result.ExitCode == 0, result.Output);
            Assert.Empty(result.OrmLiteIds);
            Assert.True(result.AssemblyWritten);
        }
    }

    [SkippableFact(DisplayName = "a definition held in a variable is not read by the build: the SQLite consumer builds "
        + "and the run-time refusal remains")]
    public void A_definition_held_in_a_variable_builds()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.Build(Held, providerPackages: "Sqlite");

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Empty(result.OrmLiteIds);
    }
}
