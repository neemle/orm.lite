using Neemle.OrmLite.Tests.Integration.ConsumerBuild;

namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// Section 803 reviewer test (ORML-309 FULL round 1, T2, Security): a root list whose separator is a tab, a space or a line
// break keeps the ORM's root exactly once and both roots get codecs. Proposed by the cross-agent reviewer; the private
// helpers of JsonColumnBuildTests are copied here unchanged (mechanical placement fix).
public sealed class RootListSeparatorBuildTests
{
    private const string Entity = """
        public sealed record Layout(string Theme, int Columns);

        [Table("boards")]
        public class Board
        {
            [Key] public Guid Id { get; set; }

            [JsonColumn] public Layout Layout { get; set; } = new("light", 1);
        }
        """;

    private const string Own = """
        [AttributeUsage(AttributeTargets.Property)]
        public sealed class OwnRootAttribute : Attribute { }

        public sealed record Extra(int N);

        public class Holder
        {
            [OwnRoot] public Extra? Field { get; set; }
        }
        """;

    private static ConsumerBuild.Result Build(ConsumerBuild.Setup setup, string source)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        return ConsumerBuild.BuildWith(setup, source, null);
    }

    private static void AssertBuilt(ConsumerBuild.Result result)
    {
        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.True(result.AssemblyWritten);
    }

    private static void AssertCodecFor(ConsumerBuild.Result result, params string[] types)
    {
        var codecs = Directory.EnumerateFiles(result.GeneratedDirectory, "JsonLite.Codecs.g.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText).SingleOrDefault();
        Assert.True(codecs is not null, "JsonLite wrote no codec file:\n" + result.Output);
        foreach (var type in types)
            Assert.Contains(type, codecs, StringComparison.Ordinal);
    }

    [SkippableTheory(DisplayName = "S2 a root list whose separator is a tab, a space or a line break keeps the ORM's root exactly once")]
    [InlineData("\t")]
    [InlineData(" ")]
    [InlineData("&#10;")]
    public void Odd_separators_keep_the_orm_root_once(string separator)
    {
        var result = Build(new($"<JsonLiteRootAttributes>Consumer.OwnRootAttribute;{separator}Neemle.OrmLite.JsonColumnAttribute</JsonLiteRootAttributes>"),
            Own + Entity);

        AssertBuilt(result);
        AssertCodecFor(result, "Layout", "Extra");
        var configs = Directory.EnumerateFiles(Path.GetDirectoryName(result.GeneratedDirectory)!, "*.GeneratedMSBuildEditorConfig.editorconfig",
            SearchOption.AllDirectories).ToList();
        Assert.Single(configs);
        var line = File.ReadAllLines(configs[0]).Single(l => l.StartsWith("build_property.JsonLiteRootAttributes", StringComparison.Ordinal));
        Assert.Equal(1, line.Split("Neemle.OrmLite.JsonColumnAttribute").Length - 1);
    }
}
