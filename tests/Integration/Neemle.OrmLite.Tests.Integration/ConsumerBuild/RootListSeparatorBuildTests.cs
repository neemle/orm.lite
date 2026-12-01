using Neemle.OrmLite.Tests.Integration.ConsumerBuild;

namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-309 / ORML-405: whatever separates the roots of a consumer's JsonLiteRootAttributes (';', ',', a space, a tab, a
// carriage return, a line feed, any run of them), the package's target writes one comma list in which the ORM's root is
// present exactly once, so each root gets a codec. A tab used to list the ORM's root twice and a line break used to drop it
// silently (build exit 0, no codec for the [JsonColumn] type).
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

    // The ORM's root is listed by the consumer in each of these, after its own root.
    [SkippableTheory(DisplayName = "S2 a root list that names the ORM's root keeps it exactly once, whatever separates the roots")]
    [InlineData("Consumer.OwnRootAttribute; Neemle.OrmLite.JsonColumnAttribute")]
    [InlineData("Consumer.OwnRootAttribute;\tNeemle.OrmLite.JsonColumnAttribute")]
    [InlineData("Consumer.OwnRootAttribute;&#10;Neemle.OrmLite.JsonColumnAttribute")]
    [InlineData("Consumer.OwnRootAttribute\tNeemle.OrmLite.JsonColumnAttribute")]
    [InlineData("Consumer.OwnRootAttribute&#13;&#10;  Neemle.OrmLite.JsonColumnAttribute")]
    [InlineData("Consumer.OwnRootAttribute,\t&#10;Neemle.OrmLite.JsonColumnAttribute;")]
    public void A_listed_orm_root_stays_once(string list) => AssertRootOnce(list);

    // The ORM's root is not listed: it is added, after a list that ends in a line break or is spread over several lines.
    [SkippableTheory(DisplayName = "S2 a root list that does not name the ORM's root gets it added, whatever separates the roots")]
    [InlineData("Consumer.OwnRootAttribute&#10;")]
    [InlineData("&#10;Consumer.OwnRootAttribute&#10;")]
    [InlineData("Consumer.OwnRootAttribute\tOther.UnusedAttribute")]
    [InlineData("Consumer.OwnRootAttribute&#10;Other.UnusedAttribute&#13;&#10;")]
    [InlineData(";;Consumer.OwnRootAttribute,;,Other.UnusedAttribute;;")]
    [InlineData(",&#10;;Consumer.OwnRootAttribute \t ,, ")]
    public void An_unlisted_orm_root_is_added(string list) => AssertRootOnce(list);

    private static void AssertRootOnce(string list)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.BuildWith(new($"<JsonLiteRootAttributes>{list}</JsonLiteRootAttributes>"), Own + Entity, null);

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.True(result.AssemblyWritten);
        var codecs = Directory.EnumerateFiles(result.GeneratedDirectory, "JsonLite.Codecs.g.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText).SingleOrDefault();
        Assert.True(codecs is not null, "JsonLite wrote no codec file:\n" + result.Output);
        Assert.Contains("Layout", codecs, StringComparison.Ordinal);
        Assert.Contains("Extra", codecs, StringComparison.Ordinal);
        var configs = Directory.EnumerateFiles(Path.GetDirectoryName(result.GeneratedDirectory)!, "*.GeneratedMSBuildEditorConfig.editorconfig",
            SearchOption.AllDirectories).ToList();
        Assert.Single(configs);
        var line = File.ReadAllLines(configs[0]).Single(l => l.StartsWith("build_property.JsonLiteRootAttributes", StringComparison.Ordinal));
        Assert.Equal(1, line.Split("Neemle.OrmLite.JsonColumnAttribute").Length - 1);
        Assert.DoesNotContain(";", line, StringComparison.Ordinal);
        // No empty entry: a leading, trailing or doubled separator of the consumer's list leaves nothing behind.
        var value = line.Split('=', 2)[1].Trim();
        Assert.DoesNotContain(",,", value, StringComparison.Ordinal);
        Assert.False(value.StartsWith(',') || value.EndsWith(','), "the root list has an empty entry: " + value);
    }
}
