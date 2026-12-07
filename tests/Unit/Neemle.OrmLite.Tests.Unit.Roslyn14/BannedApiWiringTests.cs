using System.Reflection;

namespace Neemle.OrmLite.Tests.Unit.Roslyn14;

/// <summary> The banned-API analyzer over tests/engine-apis.txt is wired into this project by an analyzer package and by
/// the target of build/EngineApisBannedSymbols.targets, which copies the one list into obj/ under the name the analyzer
/// reads. Nothing at runtime tells that the wiring is there (an analyzer with no list bans nothing, silently), so this
/// class reads what the build left: the copy exists and is the list, and the project names the analyzer package
/// (ORML-356, post-DEV verification; the Unit project proves the analyzer itself in BannedApiProofTests). </summary>
public sealed class BannedApiWiringTests
{
    private static string Metadata(string key) =>
        typeof(BannedApiWiringTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == key).Value!;

    [Fact(DisplayName = "the build copied tests/engine-apis.txt for the banned-API analyzer of the Roslyn 4.14 harness, unchanged")]
    public void The_engine_list_is_the_banned_symbols_file()
    {
        var copy = Metadata("BannedSymbolsCopy");

        Assert.StartsWith("BannedSymbols", Path.GetFileName(copy), StringComparison.Ordinal);
        Assert.True(File.Exists(copy), "the target of build/EngineApisBannedSymbols.targets did not run for this project: " + copy);
        Assert.Equal(
            File.ReadAllText(Path.Combine(Repository.Root, "tests", "engine-apis.txt")),
            File.ReadAllText(copy));
    }

    [Fact(DisplayName = "the copy of tests/engine-apis.txt is among the additional files that the compiler of the Roslyn 4.14 harness receives")]
    public void The_copy_is_an_additional_file_of_the_compiler()
    {
        // an analyzer that is loaded and given no list bans nothing, silently: the item that hands the copy to the compiler
        // is what makes the ban real, and the copy existing on disk (above) does not prove it. The snapshot is written by the
        // shared target after CoreCompile, so an item that a target adds or removes before it is seen. A build that keeps the
        // item and silences the rule (NoWarn, severity, RunAnalyzers) is not: only a build of a planted violation would.
        var snapshot = Metadata("AdditionalFilesOfTheCompiler");

        Assert.True(File.Exists(snapshot),
            "the target EngineApisHandOffSnapshot of build/EngineApisBannedSymbols.targets did not write " + snapshot);
        var files = File.ReadAllLines(snapshot);

        Assert.True(files.Any(f => Path.GetFileName(f) == "BannedSymbols.engine-apis.txt"),
            "the compiler of this project received no BannedSymbols.engine-apis.txt, so the banned-API analyzer has no list; it received: "
            + string.Join(", ", files));
    }

    [Fact(DisplayName = "the Roslyn 4.14 harness names the banned-API analyzer package and imports the target that feeds it")]
    public void The_project_names_the_analyzer_and_the_target()
    {
        var csproj = File.ReadAllText(Path.Combine(Repository.Root, "tests", "Unit",
            "Neemle.OrmLite.Tests.Unit.Roslyn14", "Neemle.OrmLite.Tests.Unit.Roslyn14.csproj"));

        Assert.Contains("<PackageReference Include=\"Microsoft.CodeAnalysis.BannedApiAnalyzers\" Version=\"3.3.4\" PrivateAssets=\"all\" />",
            csproj, StringComparison.Ordinal);
        Assert.Contains("<Import Project=\"../../../build/EngineApisBannedSymbols.targets\" />", csproj, StringComparison.Ordinal);
    }
}
