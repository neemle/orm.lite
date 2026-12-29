using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class GeneratedLineWidthTests
{
    private const int Width = 120;

    private static readonly HashSet<string> LongOnMain = new(StringComparer.Ordinal);

    public static IEnumerable<object[]> Names() => GeneratedSourceGoldenTests.Fixtures.Keys
        .Concat(GeneratedTokenFixtures.Sources.Keys).Select(name => new object[] { name });

    [Theory(DisplayName = "no generated line of a token-golden fixture is over 120 characters unless main leaves it so")]
    [MemberData(nameof(Names))]
    public void No_unlisted_line_is_too_long(string name)
    {
        var source = GeneratedSourceGoldenTests.Fixtures.TryGetValue(name, out var found)
            ? found : GeneratedTokenFixtures.Sources[name];

        var (documents, _) = GeneratorRun.Documents(source);

        Assert.NotEmpty(documents);
        var offending = documents.SelectMany(document => document.Source.Split('\n'))
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.Length > Width && !LongOnMain.Contains(line.Trim())).ToArray();
        Assert.True(offending.Length == 0, name + ":\n" + string.Join("\n", offending));
    }
}
