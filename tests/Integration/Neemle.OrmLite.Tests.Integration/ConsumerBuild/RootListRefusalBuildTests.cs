using Neemle.OrmLite.Tests.Integration.ConsumerBuild;

namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-429: a consumer's JsonLiteRootAttributes is TEXT until it has been checked. The package's target used to decode
// %XX escapes after it had normalised the list (a doubled escape such as %250A then wrote a real line break into the
// editorconfig file the property is written to) and handed the result to an item Include (a '*' or '?' was a file
// wildcard, '@(Compile)' an item reference). Now every entry must be a type name, and any other list fails the build
// with ORMLITE061 before the list is written to the editorconfig file; the message shows the list with every other
// character as '?'.
public sealed class RootListRefusalBuildTests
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

    // A root that is a nested type and one that is a generic type, spelled as JsonLite matches them (metadata name).
    private const string Spelled = """
        public class Outer
        {
            [AttributeUsage(AttributeTargets.Property)]
            public sealed class NestedRootAttribute : Attribute { }
        }

        [AttributeUsage(AttributeTargets.Property)]
        public sealed class GenericRootAttribute<T> : Attribute { }

        public sealed record FromNested(int N);

        public sealed record FromGeneric(int N);

        public class Holder
        {
            [Outer.NestedRoot] public FromNested? Nested { get; set; }

            [GenericRoot<int>] public FromGeneric? Generic { get; set; }
        }
        """;

    // The value is written into the consumer's project file as it stands (XML text), so each row is what a person
    // types. The second argument is the shown form the error must carry: every character outside letters, digits, '_',
    // '.' and ',' is a '?', and ';' and other separators have become ','.
    [SkippableTheory(DisplayName = "AC1 AC2 AC3 a list that is not type names fails with ORMLITE061")]
    [InlineData("A.X%250AEvil.Line", "A.X?0AEvil.Line")]
    [InlineData(
        "A.X%250Abuild_property.OrmLiteProviders%2520=%2520injected%250A",
        "A.X?0Abuild_property.OrmLiteProviders?20??20injected?0A")]
    [InlineData("*", "?")]
    [InlineData("A.X;?.txt", "A.X,?.txt")]
    [InlineData("A.X;%2A.txt", "A.X,?.txt")]
    [InlineData("A.X;%3F", "A.X,?")]
    [InlineData("@(Compile)", "??Compile?")]
    [InlineData("A.X;$Evil", "A.X,?Evil")]
    [InlineData("A.X'Evil", "A.X?Evil")]
    [InlineData("A.X&quot;Evil", "A.X?Evil")]
    [InlineData("A.X\\Evil", "A.X?Evil")]
    [InlineData("A.X..Evil", "A.X..Evil")]
    [InlineData("1.Evil", "1.Evil")]
    [InlineData("A.X=Evil", "A.X?Evil")]
    [InlineData("A.X*Evil", "A.X?Evil")]
    [InlineData("A.X?Evil", "A.X?Evil")]
    [InlineData("A*", "A?")]
    [InlineData("A.X@Evil", "A.X?Evil")]
    [InlineData("A.X@(Compile)", "A.X??Compile?")]
    [InlineData("A.X$Evil", "A.X?Evil")]
    [InlineData("Consumer.GenericRootAttribute`\u0661", "Consumer.GenericRootAttribute??")]
    [InlineData("Consumer.GenericRootAttribute`1\u0663", "Consumer.GenericRootAttribute?1?")]
    public void A_list_that_is_not_type_names_fails(string list, string shown) =>
        AssertRefused(new($"<JsonLiteRootAttributes>{list}</JsonLiteRootAttributes>"), shown);

    // A control character other than white space (white space separates) comes in as a global property of the build.
    [SkippableFact(DisplayName = "AC3 a control character other than white space fails with ORMLITE061")]
    public void A_control_character_fails() => AssertRefused(
        new("", "JsonLiteRootAttributes=Consumer.OwnRootAttribute%01Evil"), "Consumer.OwnRootAttribute?Evil");

    // ORML-429, FULL, QA: a property reference after a valid first character. In the project file MSBuild expands it
    // itself, so it comes in as a global property of the build, where it stays text.
    [SkippableFact(DisplayName = "AC2 a property reference after a valid character fails with ORMLITE061")]
    public void A_property_reference_after_a_valid_character_fails() => AssertRefused(
        new("", "JsonLiteRootAttributes=Consumer.OwnRootAttribute$(Evil)"), "Consumer.OwnRootAttribute??Evil?");

    [SkippableFact(DisplayName = "AC2 an escaped wildcard in a global property fails with ORMLITE061")]
    public void An_escaped_wildcard_in_a_global_property_fails() => AssertRefused(
        new("", "JsonLiteRootAttributes=Consumer.OwnRootAttribute%3B%252A.txt"), "Consumer.OwnRootAttribute,?2A.txt");

    // 64 characters are shown and no more: the rest of a long list stays out of the build log.
    [SkippableFact(DisplayName = "AC3 the message shows the first 64 characters of the list and no more")]
    public void The_shown_form_is_cut_at_64_characters()
    {
        var head = string.Concat(Enumerable.Repeat("Consumer.Names.", 4)) + "Abcd";
        Assert.Equal(64, head.Length);
        AssertRefused(new($"<JsonLiteRootAttributes>{head}%Tail.After.Sixty.Four</JsonLiteRootAttributes>"), head);
    }

    // The spellings JsonLite matches that a plain dotted name does not cover are accepted, and each gets its codec.
    [SkippableFact(DisplayName = "AC4 a nested type and a generic type are accepted as roots")]
    public void A_nested_and_a_generic_root_are_accepted()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var list = "Consumer.Outer+NestedRootAttribute;Consumer.GenericRootAttribute`1";
        var setup = new ConsumerBuild.Setup($"<JsonLiteRootAttributes>{list}</JsonLiteRootAttributes>");
        var result = ConsumerBuild.BuildWith(setup, Spelled + Entity, null);

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        var codecs = Directory.EnumerateFiles(result.GeneratedDirectory, "JsonLite.Codecs.g.cs",
            SearchOption.AllDirectories).Select(File.ReadAllText).Single();
        Assert.Contains("FromNested", codecs, StringComparison.Ordinal);
        Assert.Contains("FromGeneric", codecs, StringComparison.Ordinal);
        Assert.Contains("Layout", codecs, StringComparison.Ordinal);
        Assert.Single(RootLines(result));
        // No file carries a line that the list did not make: only the root line holds the roots.
        Assert.All(ConfigFiles(result),
            c => Assert.DoesNotContain("Evil", File.ReadAllText(c), StringComparison.Ordinal));
    }

    private static void AssertRefused(ConsumerBuild.Setup setup, string shown)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.BuildWith(setup, Entity, null);

        Assert.True(result.ExitCode != 0, "the consumer build succeeded:\n" + result.Output);
        Assert.Equal(["ORMLITE061"], result.OrmLiteIds);
        Assert.False(result.AssemblyWritten, "the refused consumer build wrote its assembly");
        var line = result.Output.Split('\n').First(l => l.Contains("error ORMLITE061:", StringComparison.Ordinal));
        // The message ends in the shown form, and carries no raw '%' of an escape and no raw quote.
        Assert.Contains(": " + shown + " [", line, StringComparison.Ordinal);
        Assert.DoesNotContain("%", line, StringComparison.Ordinal);
        // The target stops before the list reaches the editorconfig file: none was written.
        Assert.Empty(ConfigFiles(result));
    }

    private static IEnumerable<string> ConfigFiles(ConsumerBuild.Result result) => Directory.EnumerateFiles(
        Path.GetDirectoryName(result.GeneratedDirectory)!, "*.GeneratedMSBuildEditorConfig.editorconfig",
        SearchOption.AllDirectories);

    private static List<string> RootLines(ConsumerBuild.Result result) => ConfigFiles(result)
        .SelectMany(File.ReadAllLines)
        .Where(l => l.StartsWith("build_property.JsonLiteRootAttributes", StringComparison.Ordinal)).ToList();
}
