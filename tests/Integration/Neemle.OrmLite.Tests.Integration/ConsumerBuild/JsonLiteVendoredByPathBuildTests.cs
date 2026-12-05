using Neemle.OrmLite.Tests.Integration.ConsumerBuild;

namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-429, FULL, round 1. Two configurations the shipped ConsumerBuild tests never build: a Neemle.JsonLite analyzer
// that reaches the compiler as a plain path item (no NuGetPackageId), and a global property of the build named
// OrmLiteJsonLiteGenerator. In both the target's answer must be the target's own, not the project's shape of it.
public sealed class JsonLiteVendoredByPathBuildTests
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

    // The project takes the restored analyzer out of @(Analyzer) and puts the same file back as a path item: the file
    // reaches the compiler, the NuGetPackageId metadata does not. This is a vendored or project-referenced analyzer.
    private const string VendorByPath = """
        <Target Name="VendorJsonLiteAnalyzer" AfterTargets="ResolveLockFileAnalyzers">
          <ItemGroup>
            <_VendoredJsonLite Include="@(Analyzer)" Condition="'%(Analyzer.NuGetPackageId)' == 'Neemle.JsonLite'" />
            <Analyzer Remove="@(Analyzer)" Condition="'%(Analyzer.NuGetPackageId)' == 'Neemle.JsonLite'" />
            <Analyzer Include="@(_VendoredJsonLite->'%(FullPath)')" NuGetPackageId="" />
          </ItemGroup>
        </Target>
        """;

    private const string DropAnalyzer = """
        <Target Name="DropJsonLiteAnalyzer" AfterTargets="ResolveLockFileAnalyzers">
          <ItemGroup>
            <Analyzer Remove="@(Analyzer)" Condition="'%(Analyzer.NuGetPackageId)' == 'Neemle.JsonLite'" />
          </ItemGroup>
        </Target>
        """;

    [SkippableFact(DisplayName = "AC1 an analyzer given by path is loaded: JsonLite writes the codec, no ORMLITE062")]
    public void An_analyzer_given_by_path_is_not_reported_as_missing()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.BuildWith(new ConsumerBuild.Setup("") { Body = VendorByPath }, Entity, null);

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        // The configuration works: JsonLite's generator ran and wrote the codec.
        var codecs = Directory.EnumerateFiles(result.GeneratedDirectory, "JsonLite.Codecs.g.cs",
            SearchOption.AllDirectories).Select(File.ReadAllText).SingleOrDefault();
        Assert.True(codecs is not null, "JsonLite wrote no codec file:\n" + result.Output);
        Assert.Contains("Layout", codecs, StringComparison.Ordinal);
        // ... so the build must not claim the generator is missing.
        Assert.DoesNotContain("ORMLITE062", result.Output, StringComparison.Ordinal);
        Assert.EndsWith("= true", GeneratorLine(result), StringComparison.Ordinal);
    }

    [SkippableFact(DisplayName = "AC2 the value is the target's: a global property never reaches the editorconfig")]
    public void A_global_value_is_not_written_to_the_editorconfig()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var setup = new ConsumerBuild.Setup("", "OrmLiteJsonLiteGenerator=not-a-boolean") { Body = DropAnalyzer };
        var result = ConsumerBuild.BuildWith(setup, Entity, null);

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.Single(NotLoadedWarnings(result));
        Assert.EndsWith("= false", GeneratorLine(result), StringComparison.Ordinal);
    }

    // The value is taken when the package's target runs, before the compiler's configuration file is written. A project
    // target that takes the analyzer out later is not seen: the documented limit of ORMLITE062.
    private const string LateDrop = """
        <Target Name="LateDropJsonLiteAnalyzer" BeforeTargets="CoreCompile" DependsOnTargets="ResolveLockFileAnalyzers">
          <ItemGroup>
            <Analyzer Remove="@(Analyzer)" Condition="'%(Analyzer.NuGetPackageId)' == 'Neemle.JsonLite'" />
          </ItemGroup>
        </Target>
        """;

    [SkippableFact(DisplayName = "AC3 an analyzer removed just before the compiler runs is not seen, no ORMLITE062")]
    public void A_removal_after_the_value_is_taken_is_not_seen()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.BuildWith(new ConsumerBuild.Setup("") { Body = LateDrop }, Entity, null);

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.DoesNotContain("ORMLITE062", result.Output, StringComparison.Ordinal);
        Assert.EndsWith("= true", GeneratorLine(result), StringComparison.Ordinal);
    }

    private static string[] NotLoadedWarnings(ConsumerBuild.Result result) => result.Output.Split('\n')
        .Where(l => l.Contains("warning ORMLITE062:", StringComparison.Ordinal))
        .Select(l => l.Trim()).Distinct().ToArray();

    private static string GeneratorLine(ConsumerBuild.Result result) => Directory
        .EnumerateFiles(Path.GetDirectoryName(result.GeneratedDirectory)!,
            "*.GeneratedMSBuildEditorConfig.editorconfig", SearchOption.AllDirectories)
        .SelectMany(File.ReadAllLines)
        .Single(l => l.StartsWith("build_property.OrmLiteJsonLiteGenerator", StringComparison.Ordinal));
}
