using Neemle.OrmLite.Tests.Integration.ConsumerBuild;

namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// Section 803 reviewer test (ORML-309 FULL round 2, T11): a [JsonColumn] of a generic type whose argument is a user type
// builds, and JsonLite writes a codec that names it. Proposed by the cross-agent reviewer; placed with mechanical fixes only.
public sealed class NestedShapeBuildTests
{
    private const string Entity = """
        public readonly record struct Origin(int X, int Y);

        public sealed record Layout(string Theme, IReadOnlyList<Origin> Pins);

        [Table("boards")]
        public class Board
        {
            [Key] public Guid Id { get; set; }

            [JsonColumn] public List<Dictionary<string, Origin?>> Trail { get; set; } = [];

            [JsonColumn] public Layout? Shape { get; set; }
        }
        """;

    [SkippableFact(DisplayName = "S6b a nested generic [JsonColumn] of a user type builds, and JsonLite writes the codec of that type")]
    public void Nested_generic_of_a_user_type_builds()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.BuildWith(new(""), Entity, null);

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.True(result.AssemblyWritten);
        var codecs = Directory.EnumerateFiles(result.GeneratedDirectory, "JsonLite.Codecs.g.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText).SingleOrDefault();
        Assert.True(codecs is not null, "JsonLite wrote no codec file:\n" + result.Output);
        Assert.Contains("Origin", codecs, StringComparison.Ordinal);
    }
}
