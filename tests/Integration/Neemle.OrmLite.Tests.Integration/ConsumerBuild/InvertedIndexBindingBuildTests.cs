namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-289 (ORML-412 S9: the first term is a parameter of its own): the new CreateIndex(name, table, IndexMethod, IndexTerm first,
// params IndexTerm[] rest) overload carries
// [OverloadResolutionPriority(-1)], which the compiler honours from C# 13. A real `dotnet build` of the packed library is
// the only place that proves, at C# 13 and 14, that no call that bound before binds differently and that the new shapes
// bind to the new overload; the same build runs the capability analyzer, so it also proves ORMLITE016 for the new members
// and, through the Generator being measured in this tier, covers every branch of the analyzer rows.
public sealed class InvertedIndexBindingBuildTests
{
    // Every call shape of 279's table that compiles today, the shapes with a method, and the five JsonKeyOf order cases.
    // The build is meant to succeed, so the one mark is never matched to an error.
    private const string Fixture = """
        public static class Migrations
        {
            public static void /*@*/Run(MigrationBuilder b, JsonValueOrder dynamicOrder)
            {
                string[] columns = ["a"];
                IndexTerm[] terms = [IndexTerm.Asc("a")];
                b.CreateIndex("i", "t", null, null);
                b.CreateUniqueIndex("i", "t", null, null);
                b.CreateIndex("i", "t", null, default);
                b.CreateUniqueIndex("i", "t", null, default);
                b.CreateIndex("i", "t", default, default);
                b.CreateIndex("i", "t", "a", "b");
                b.CreateIndex("i", "t", columns);
                b.CreateIndex("i", "t", terms);
                b.CreateIndex("i", "t", IndexTerm.Asc("a"), IndexTerm.Desc("b"));
                b.CreateUniqueIndex("i", "t", columns, IndexCondition.Null("deleted_at"));
                b.CreateIndex("i", "t", terms, IndexCondition.NotNull("closed_at"));
                b.CreateIndex("i", "t", default(IndexMethod), IndexTerm.Asc("a"));
                b.CreateIndex("i", "t", IndexMethod.BTree, "a", "b");
                b.CreateIndex("i", "t", IndexMethod.Inverted(InvertedOperatorClass.TrigramText), IndexTerm.Asc("a"));
                b.CreateIndex("i", "t", IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment), IndexTerm.JsonKeyOf("d", "k"), "x");
                b.CreateIndex("i", "t", IndexTerm.JsonKeyOf("d", "k"));
                b.CreateIndex("i", "t", IndexTerm.JsonKeyOf("d", "k", JsonValueOrder.Text));
                b.CreateIndex("i", "t", IndexTerm.JsonKeyOf("d", "k", dynamicOrder));
            }
        }
        """;

    private const string Typed = """
        public static class Migrations
        {
            public static void Run(MigrationBuilder b)
            {
                b.CreateIndex("i", "t", /*@*/IndexTerm.JsonKeyOf("d", "k", JsonValueOrder.Number));
                b.CreateIndex("i", "t", /*@*/IndexTerm.JsonKeyOf("d", "k", JsonValueOrder.Boolean));
            }
        }
        """;

    private const string Inverted = """
        public static class Migrations
        {
            public static void Run(MigrationBuilder b)
            {
                var method = /*@*/IndexMethod.Inverted(InvertedOperatorClass.TrigramText);
                b.CreateIndex("i", "t", method, IndexTerm.Asc("a"));
            }
        }
        """;

    [SkippableTheory(DisplayName = "the existing call shapes still build and the method shapes bind, at the SDK's C# and at C# 13, in a real consumer build")]
    [InlineData(null)]
    [InlineData("13")]
    public void Call_shapes_build_at_each_language_version(string? langVersion)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        // The SQLite package's manifest holds InvertedIndex=None, so the fixture that builds holds no Inverted call that
        // the analyzer would refuse: the Inverted calls above are in a build that names no provider package.
        var result = langVersion is null ? ConsumerBuild.Build(Fixture) : ConsumerBuild.BuildAt(langVersion, Fixture);

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.Empty(result.Errors);
        Assert.True(result.AssemblyWritten, "the consumer build wrote no assembly:\n" + result.Output);
    }

    // ORML-412 S9: the method overload takes a first term, so a method with no term has no overload to bind. The C# 12 outcome
    // (CS1503) is RoundTwoOverloadShapeTests'; here the SDK's C# and C# 13 are measured in a real build, where the error is
    // CS1503 or CS7036 and never CS0121 (an ambiguity) and never a build that succeeds by binding another overload.
    private const string TermLess = """
        public static class Migrations
        {
            public static void Run(MigrationBuilder b)
            {
                b.CreateIndex("i", "t", IndexMethod.BTree);
            }
        }
        """;

    [SkippableTheory(DisplayName = "a method with no index term does not compile, at the SDK's C# and at C# 13, and the error is no ambiguity")]
    [InlineData(null)]
    [InlineData("13")]
    public void A_method_with_no_term_does_not_compile(string? langVersion)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = langVersion is null ? ConsumerBuild.Build(TermLess) : ConsumerBuild.BuildAt(langVersion, TermLess);

        Assert.NotEqual(0, result.ExitCode);
        var ids = result.Errors.Select(e => e.Id).Distinct().ToList();
        Assert.Contains(ids, id => id is "CS1503" or "CS7036");
        Assert.DoesNotContain("CS0121", ids);
    }

    [SkippableFact(DisplayName = "IndexMethod.Inverted is refused by ORMLITE016 against the SQLite package, wherever its result is used")]
    public void Inverted_is_refused_for_sqlite()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        ConsumerBuild.Build(Inverted, null, "Sqlite").AssertRefused("ORMLITE016", "InvertedIndex");
    }

    [SkippableFact(DisplayName = "a constant Number or Boolean JSON key term is refused by ORMLITE016 against the PostgreSQL package, and a Text one is not")]
    public void Typed_key_is_refused_for_postgres()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        ConsumerBuild.Build(Typed, null, "Postgres").AssertRefused("ORMLITE016", "TypedJsonKeyIndex", "TypedJsonKeyIndex");
        // PostgreSQL holds InvertedIndex Native and a Text or omitted order needs nothing it lacks. ORML-412 S2 (701.1): the one
        // non-constant order of the fixture (dynamicOrder) could be a Number, which PostgreSQL refuses, so the build still
        // succeeds (ORMLITE063 is a warning) and now reports that call, and only that call, by ORMLITE063.
        var text = ConsumerBuild.Build(Fixture, null, "Postgres");
        Assert.True(text.ExitCode == 0, "the consumer build failed:\n" + text.Output);
        Assert.Equal(["ORMLITE063"], text.OrmLiteIds);
        Assert.Single(text.Output.Split('\n').Where(l => l.Contains("warning ORMLITE063", StringComparison.Ordinal)).Distinct());
    }
}
