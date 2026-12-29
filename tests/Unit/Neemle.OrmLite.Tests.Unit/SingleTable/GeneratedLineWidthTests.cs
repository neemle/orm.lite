using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class GeneratedLineWidthTests
{
    private const int Width = 120;

    private static readonly string[] Breaks = ["\r\n", "\r", "\n"];

    private static readonly HashSet<string> LongOnMain = new(StringComparer.Ordinal);

    public static IEnumerable<object[]> Names() => GeneratedSourceGoldenTests.Fixtures.Keys
        .Union(GeneratedTokenFixtures.Sources.Keys).Select(name => new object[] { name });

    [Theory(DisplayName =
        "no generated line of a token-golden fixture is over 120 characters unless main leaves it so")]
    [MemberData(nameof(Names))]
    public void No_unlisted_line_is_too_long(string name)
    {
        var sets = new IReadOnlyDictionary<string, string>[]
            { GeneratedSourceGoldenTests.Fixtures, GeneratedTokenFixtures.Sources };

        var runs = sets.Where(set => set.ContainsKey(name))
            .Select(set => GeneratorRun.Documents(set[name]).Documents).ToArray();

        Assert.All(runs, documents => Assert.NotEmpty(documents));
        var offending = runs.SelectMany(documents => documents)
            .SelectMany(document => document.Source.Split(Breaks, StringSplitOptions.None))
            .Where(line => line.Length > Width && !LongOnMain.Contains(line)).ToArray();
        Assert.True(offending.Length == 0, name + ":\n" + string.Join("\n", offending));
    }
}
