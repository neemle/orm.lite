using System.Reflection;

namespace Neemle.OrmLite.Tests.Unit.Purity;

// ORML-356, post-DEV verification (second round). The banned-API analyzer is loaded by a package reference and fed by the
// copy of tests/engine-apis.txt, which build/EngineApisBannedSymbols.targets adds to the additional files of the compiler.
// BannedApiProofTests runs the analyzer on planted code with the list handed in by hand, so it cannot see the hand-off:
// with the item deleted the project builds a violation with no RS0030 and every other test of this folder stays green. The
// project writes the additional files that its compiler receives into an assembly metadata value (the Unit csproj), and
// this class reads it. A real planted-violation build is not a test of this tier: it needs a process, which the engine
// list itself bans here.
public sealed class BannedApiHandOffTests
{
    [Fact(DisplayName = "the copy of tests/engine-apis.txt is among the additional files that the compiler of this project receives")]
    public void The_engine_list_is_an_additional_file_of_the_compiler()
    {
        var files = typeof(BannedApiHandOffTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "AdditionalFilesOfTheCompiler").Value!
            .Split('|', StringSplitOptions.RemoveEmptyEntries);

        Assert.Contains(files, f => Path.GetFileName(f) == "BannedSymbols.engine-apis.txt");
    }
}
