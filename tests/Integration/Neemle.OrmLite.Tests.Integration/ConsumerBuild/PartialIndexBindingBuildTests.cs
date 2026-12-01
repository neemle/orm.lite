namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-279: the filtered CreateIndex and CreateUniqueIndex overloads must not change what an existing call binds to. Two
// untyped nulls after the table name fit both the earlier params overloads and the new filtered ones; the filtered ones
// carry [OverloadResolutionPriority(-1)], which the compiler honours from C# 13 (net10.0 consumers build at C# 14), so the
// call keeps its binding. A real `dotnet build` of the packed library is the only place that proves it: the in-process
// compilations of the Unit tier use a Roslyn that predates the attribute.
public sealed class PartialIndexBindingBuildTests
{
    // The fixture helper wants one mark; this build is meant to succeed, so the mark is never matched to an error.
    private const string Fixture = """
        public static class Migrations
        {
            public static void /*@*/Run(MigrationBuilder b)
            {
                b.CreateIndex("i", "t", null, null);
                b.CreateUniqueIndex("i", "t", null, null);
                b.CreateIndex("i", "t", null, default);
                b.CreateUniqueIndex("i", "t", null, default);
                b.CreateIndex("i", "t", "a", "b");
                b.CreateUniqueIndex("i", "t", ["a"], IndexCondition.Null("deleted_at"));
                b.CreateIndex("i", "t", [IndexTerm.Asc("a")], IndexCondition.NotNull("closed_at"), IndexCondition.Of("n", IndexFilterOp.Less, 5L));
            }
        }
        """;

    [SkippableFact(DisplayName = "two untyped nulls after the table name still bind to the unfiltered overloads and a filtered call binds to the filtered ones, in a real consumer build")]
    public void Existing_null_calls_build_and_filtered_calls_bind()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        // The SQLite package brings its capability manifest, so the capability analyzer reads every call of the fixture too;
        // SQLite holds PartialIndex Native, so the filtered calls raise no ORMLITE016.
        var result = ConsumerBuild.Build(Fixture, null, "Sqlite");

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.Empty(result.Errors);
        Assert.True(result.AssemblyWritten, "the consumer build wrote no assembly:\n" + result.Output);
    }
}
