using Neemle.OrmLite.Tests.Unit.Gates;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class GeneratedPassTokenGoldenTests(ITestOutputHelper output)
{
    private const string GoldenFile = "generated-token-golden-passes.txt";

    private static string[] Recorded() => File.ReadAllLines(Path.Combine(GeneratorRoslynParseCensusTests.Root(),
        "tests", "Unit", "Neemle.OrmLite.Tests.Unit", "SingleTable", GoldenFile));

    public static IEnumerable<object[]> Names() =>
        GeneratedPassFixtures.Sources.Keys.Select(name => new object[] { name });

    [Theory(DisplayName = "each generated document of an augment-pass fixture keeps its tokens and its diagnostic ids")]
    [MemberData(nameof(Names))]
    public void Generated_tokens_are_unchanged(string name)
    {
        var (documents, diagnosticIds) = GeneratorRun.Documents(GeneratedPassFixtures.Sources[name]);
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

    [Fact(DisplayName = "every line of the augment-pass golden names a fixture and every fixture has its line")]
    public void The_golden_and_the_fixtures_match() =>
        Assert.Equal(GeneratedPassFixtures.Sources.Keys, Recorded().Select(line => line.Split('\t')[0]));
}
