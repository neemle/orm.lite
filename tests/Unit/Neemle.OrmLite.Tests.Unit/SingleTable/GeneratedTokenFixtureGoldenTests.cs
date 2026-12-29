using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Gates;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class GeneratedTokenFixtureGoldenTests(ITestOutputHelper output)
{
    private const string GoldenFile = "generated-token-fixture-golden.txt";

    private static string[] Recorded() => File.ReadAllLines(Path.Combine(GeneratorRoslynParseCensusTests.Root(),
        "tests", "Unit", "Neemle.OrmLite.Tests.Unit", "SingleTable", GoldenFile));

    public static IEnumerable<object[]> Names() =>
        GeneratedTokenFixtures.Sources.Keys.Select(name => new object[] { name });

    [Theory(DisplayName = "each generated document of an added fixture keeps its tokens and its diagnostic ids")]
    [MemberData(nameof(Names))]
    public void Generated_tokens_are_unchanged(string name)
    {
        var (documents, diagnosticIds) = GeneratorRun.Documents(GeneratedTokenFixtures.Sources[name]);
        foreach (var (hintName, source) in documents)
        {
            output.WriteLine("=== " + name + " / " + hintName);
            output.WriteLine(source);
        }

        var ids = diagnosticIds.Count == 0 ? "-" : string.Join(",", diagnosticIds);
        var actual = name + "\t" + GeneratedTokenGoldenTests.Hash(documents) + "\t" + documents.Count + "\t" + ids;
        output.WriteLine("golden\t" + actual);
        var recorded = Recorded().Single(line => line.StartsWith(name + "\t", StringComparison.Ordinal));

        Assert.Equal(recorded, actual);
    }

    [Theory(DisplayName = "each added fixture compiles with its generated source")]
    [MemberData(nameof(Names))]
    public void The_generated_source_compiles(string name)
    {
        var run = MappingGenerator.Run(GeneratedTokenFixtures.Sources[name]);

        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Theory(DisplayName = "each added fixture compiles under the generator configuration whose tokens are pinned")]
    [MemberData(nameof(Names))]
    public void The_pinned_source_compiles(string name)
    {
        var compiled = GeneratorRun.Compiled(GeneratedTokenFixtures.Sources[name]);

        Assert.Empty(compiled.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact(DisplayName = "every line of the added golden names a fixture and every fixture has its line")]
    public void The_golden_and_the_fixtures_match() =>
        Assert.Equal(GeneratedTokenFixtures.Sources.Keys, Recorded().Select(line => line.Split('\t')[0]));
}
