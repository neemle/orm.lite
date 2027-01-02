using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

public sealed class CapabilityManifestTests
{
    private const string Priced = Slice.Usings + """
        [Table("goods")] public class Goods
        {
            public System.Guid Id { get; set; }
            public Jsonb Raw { get; set; }
            public decimal Price { get; set; }
        }
        """;

    [Fact(DisplayName = "only an ormlite.capabilities file with the txt suffix is a manifest, and only a key=value line states a level")]
    public void Other_files_and_other_lines_state_nothing()
    {
        var run = Slice.Generate(
            Slice.Compilation(Priced),
            [
                Slice.Text(
                    "ormlite.capabilities.review.txt",
                    "NoSeparator\n=Native\nExactDecimal=Native=None\n  JsonDocument = Native  \n"),
                Slice.Text("ormlite.capabilities.silent.txt", null),
                Slice.Text("ormlite.capabilities.ghost.md", Slice.Levels()),
                Slice.Text("capabilities.spare.txt", Slice.Levels()),
            ],
            [("OrmLiteProviders", "review;silent;ghost;spare")]);

        Slice.Same(
            [
                NoManifest("ghost"),
                NoManifest("spare"),
                Refused("review", "the decimal property 'Price'", "ExactDecimal"),
                Refused("silent", "the Jsonb property 'Raw'", "JsonDocument"),
                Refused("silent", "the decimal property 'Price'", "ExactDecimal"),
            ],
            run.Diagnostics);
    }

    [Fact(DisplayName = "a retained driver keeps its outputs for an equal manifest and renews them for one changed level")]
    public void The_pipeline_compares_manifests_by_their_levels()
    {
        var compilation = Slice.Compilation(Priced);
        var first = Slice.Text("ormlite.capabilities.review.txt", "JsonDocument=Native\nExactDecimal=None\n");
        var equal = Slice.Text("ormlite.capabilities.review.txt", "ExactDecimal=None\nJsonDocument=Native\n");
        var changed = Slice.Text("ormlite.capabilities.review.txt", "ExactDecimal=Native\nJsonDocument=Native\n");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new OrmGenerator().AsSourceGenerator()], [first],
            optionsProvider: Slice.Options([("OrmLiteProviders", "review;ghost")]),
            driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));
        string[] both = [NoManifest("ghost"), Refused("review", "the decimal property 'Price'", "ExactDecimal")];

        driver = driver.RunGenerators(compilation);
        var before = driver.GetRunResult().Results.Single();
        Slice.Same(both, before.Diagnostics.Select(Slice.Line));

        driver = driver.ReplaceAdditionalText(first, equal).RunGenerators(compilation);
        var kept = driver.GetRunResult().Results.Single();
        Assert.All(Reasons(kept), r => Assert.True(
            r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, r.ToString()));
        Assert.NotEmpty(Reasons(kept));
        Slice.Same(both, kept.Diagnostics.Select(Slice.Line));
        Slice.InOrder(Sources(before), Sources(kept));

        driver = driver.ReplaceAdditionalText(equal, changed).RunGenerators(compilation);
        var renewed = driver.GetRunResult().Results.Single();
        Assert.Contains(IncrementalStepRunReason.Modified, Reasons(renewed));
        Slice.Same([NoManifest("ghost")], renewed.Diagnostics.Select(Slice.Line));
        Slice.InOrder(Sources(before), Sources(renewed));
    }

    [Theory(DisplayName = "two manifests are equal when the provider and every level are, and equal ones hash alike")]
    [InlineData("b=Native;a=None", "review", true)]
    [InlineData("a=None;b=Native", "other", false)]
    [InlineData("a=None;b=Emulated", "review", false)]
    [InlineData("a=None;c=Native", "review", false)]
    [InlineData("a=None", "review", false)]
    [InlineData("a=None;b=Native;c=Native", "review", false)]
    public void Manifests_compare_by_content(string levels, string provider, bool equal)
    {
        var type = Slice.Internal("ProviderManifest");
        var one = Manifest(type, "review", "a=None;b=Native");
        var other = Manifest(type, provider, levels);

        var same = (bool)type.GetMethod("Equals", [type])!.Invoke(one, [other])!;

        Assert.Equal(equal, same);
        if (equal) Assert.Equal(one.GetHashCode(), other.GetHashCode());
    }

    [Fact(DisplayName = "a manifest equals no missing manifest, and the empty provider set holds nothing")]
    public void Nothing_is_equal_to_none_and_the_empty_set_is_empty()
    {
        var type = Slice.Internal("ProviderManifest");

        var same = (bool)type.GetMethod("Equals", [type])!.Invoke(Manifest(type, "review", "a=None"), [null])!;

        Assert.False(same);
        var set = Slice.Internal("ProviderSet");
        var empty = set.GetField("Empty", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        foreach (var name in new[] { "Providers", "Manifests" })
        {
            var items = (IEnumerable)set.GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic
                | BindingFlags.Public)!.GetValue(empty)!;
            Assert.Empty(items);
        }
    }

    private static object Manifest(Type type, string provider, string levels) => Activator.CreateInstance(
        type, provider,
        levels.Split(';').Select(l => l.Split('=')).ToImmutableDictionary(l => l[0], l => l[1]))!;

    private static List<IncrementalStepRunReason> Reasons(GeneratorRunResult run) => run.TrackedOutputSteps
        .SelectMany(p => p.Value).SelectMany(s => s.Outputs).Select(o => o.Reason).ToList();

    private static List<string> Sources(GeneratorRunResult run) =>
        run.GeneratedSources.Select(s => s.HintName + "\n" + s.SourceText).ToList();

    private static string NoManifest(string provider) => Slice.Line(
        Slice.Nowhere, "ORMLITE019", DiagnosticSeverity.Warning,
        "Provider '" + provider + "' is named in OrmLiteProviders but no ormlite.capabilities." + provider
        + ".txt file was supplied as an additional file, so no declaration is checked against it");

    private static string Refused(string provider, string what, string capability) => Slice.Error(
        Slice.At(Priced, "class ", "Goods"), "ORMLITE015",
        "'Goods' declares " + what + ", which needs the " + capability + " capability; provider '" + provider
        + "' does not support it. Remove the declaration or take '" + provider + "' out of OrmLiteProviders.");
}
