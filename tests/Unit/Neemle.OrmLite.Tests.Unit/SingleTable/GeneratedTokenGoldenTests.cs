using System.Security.Cryptography;
using System.Text;
using Neemle.OrmLite.Tests.Unit.Gates;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class GeneratedTokenGoldenTests(ITestOutputHelper output)
{
    private const string GoldenFile = "generated-token-golden.txt";

    private static string[] Recorded() => File.ReadAllLines(Path.Combine(GeneratorRoslynParseCensusTests.Root(),
        "tests", "Unit", "Neemle.OrmLite.Tests.Unit", "SingleTable", GoldenFile));

    public static IEnumerable<object[]> Names() =>
        GeneratedSourceGoldenTests.Fixtures.Keys.Select(name => new object[] { name });

    internal static string Hash(IEnumerable<(string HintName, string Source)> documents)
    {
        var runs = new StringBuilder();
        foreach (var (hintName, source) in documents)
        {
            var run = GeneratedCodeEquivalence.Run(source);
            runs.Append("document ").Append(hintName.Length).Append(':').Append(hintName)
                .Append(' ').Append(run.Length).Append('\n').Append(run);
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(runs.ToString())));
    }

    [Theory(DisplayName = "each generated document of a fixture keeps its tokens, and the fixture its diagnostic ids")]
    [MemberData(nameof(Names))]
    public void Generated_tokens_are_unchanged(string name)
    {
        var (documents, diagnosticIds) = GeneratorRun.Documents(GeneratedSourceGoldenTests.Fixtures[name]);
        foreach (var (hintName, source) in documents)
        {
            output.WriteLine("=== " + name + " / " + hintName);
            output.WriteLine(source);
        }

        output.WriteLine("bytes\t" + name + "\t"
            + GeneratedSourceGoldenTests.DescribeGenerated(string.Join("\n", documents.Select(d => d.Source))));

        var recorded = Recorded().Single(line => line.StartsWith(name + "\t", StringComparison.Ordinal));

        var ids = diagnosticIds.Count == 0 ? "-" : string.Join(",", diagnosticIds);
        Assert.Equal(recorded, name + "\t" + Hash(documents) + "\t" + documents.Count + "\t" + ids);
    }

    [Fact(DisplayName = "every line of the token golden names a fixture and every fixture has its line")]
    public void The_golden_and_the_fixtures_match() =>
        Assert.Equal(GeneratedSourceGoldenTests.Fixtures.Keys.Order(StringComparer.Ordinal),
            Recorded().Select(line => line.Split('\t')[0]));
}
