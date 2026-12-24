namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

public sealed class AddedNodeBuildTests
{
    private const string Calls = """
        using Neemle.OrmLite.Nodes;

        public static class Migrations
        {
            public static void Run(MigrationBuilder b)
            {
                var held = new DropFunction("held");
                b.Add(held);
                b.Add((Node)(object)new DropFunction("behind_a_downcast"));
                b.Add(new DropTrigger("t", "g"));
                b.Add(/*@*/new DropFunction("f"));
                b.Add((DropFunction)/*@*/new("target_typed"));
            }
        }
        """;

    private const string Message =
        "'new DropFunction' needs the StoredFunction capability; provider 'sqlite' does not support it";

    [SkippableFact(DisplayName = "a node created at MigrationBuilder.Add is ORMLITE016 in a consumer of the SQLite "
        + "package and the other forms are not")]
    public void A_sqlite_consumer_is_refused_at_the_added_node()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        ConsumerBuild.Build(Calls, null, "Sqlite").AssertRefused("ORMLITE016", Message, Message);
    }

    [SkippableFact(DisplayName = "the same added nodes build clean in a consumer of the PostgreSQL package")]
    public void A_postgres_consumer_builds_clean()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.Build(Calls, null, "Postgres");

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.Empty(result.OrmLiteIds);
        Assert.True(result.AssemblyWritten, "the consumer build wrote no assembly:\n" + result.Output);
    }
}
