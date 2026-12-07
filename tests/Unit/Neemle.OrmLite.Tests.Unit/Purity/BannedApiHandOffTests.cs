using System.Reflection;

namespace Neemle.OrmLite.Tests.Unit.Purity;

// ORML-356, post-DEV verification (second round). The banned-API analyzer is loaded by a package reference and fed by the
// copy of tests/engine-apis.txt, which build/EngineApisBannedSymbols.targets adds to the additional files of the compiler.
// BannedApiProofTests runs the analyzer on planted code with the list handed in by hand, so it cannot see the hand-off:
// with the item deleted the project builds a violation with no RS0030 and every other test of this folder stays green. The
// shared target writes the additional files that the compiler had, after CoreCompile, into a snapshot file whose path the
// Unit csproj puts into an assembly metadata value, and this class reads that file. It sees an item that a target adds or
// removes before CoreCompile (a snapshot taken at evaluation could not). It does not see a build that keeps the item and
// silences the rule by a severity switch that names neither ban rule: only a build of a planted violation would, and that
// needs a process, which the engine list itself bans in this tier. A second snapshot, AnalyzersOfTheCompiler.txt, records
// whether analyzers were skipped (RunAnalyzers=false in a project file or on the command line) and which analyzers the
// compiler got, and the second fact reads it.
public sealed class BannedApiHandOffTests
{
    private static string Snapshot(string key) =>
        typeof(BannedApiHandOffTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == key).Value!;

    [Fact(DisplayName = "the copy of tests/engine-apis.txt is among the additional files that the compiler of this project received")]
    public void The_engine_list_is_an_additional_file_of_the_compiler()
    {
        var snapshot = typeof(BannedApiHandOffTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "AdditionalFilesOfTheCompiler").Value!;

        Assert.True(File.Exists(snapshot),
            "the target EngineApisHandOffSnapshot of build/EngineApisBannedSymbols.targets did not write " + snapshot);
        var files = File.ReadAllLines(snapshot);

        Assert.True(files.Any(f => Path.GetFileName(f) == "BannedSymbols.engine-apis.txt"),
            "the compiler of this project received no BannedSymbols.engine-apis.txt, so the banned-API analyzer has no list; it received: "
            + string.Join(", ", files));
    }

    [Fact(DisplayName = "the compiler of this project ran the banned-API analyzer: analyzers were not switched off and it is among the analyzers the compiler got")]
    public void The_banned_api_analyzer_ran()
    {
        var snapshot = Snapshot("AnalyzersOfTheCompiler");

        Assert.True(File.Exists(snapshot),
            "the target EngineApisHandOffSnapshot of build/EngineApisBannedSymbols.targets did not write " + snapshot);
        var lines = File.ReadAllLines(snapshot);

        // RunAnalyzers=false, or RunAnalyzersDuringBuild=false with RunAnalyzers unset, in a project file or on the command line
        Assert.False(lines.Contains("SkipAnalyzers=true"),
            "the build skipped analyzers, so the banned-API ban is not applied; the compiler got: " + string.Join(", ", lines));
        Assert.True(lines.Contains("Analyzer=Microsoft.CodeAnalysis.CSharp.BannedApiAnalyzers.dll"),
            "the compiler of this project got no banned-API analyzer; it got: " + string.Join(", ", lines));
    }
}
