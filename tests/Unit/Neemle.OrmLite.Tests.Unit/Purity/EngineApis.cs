namespace Neemle.OrmLite.Tests.Unit.Purity;

// tests/engine-apis.txt, read as the BannedSymbols file it is: one "<documentation id>;<message>" per line, // comments and
// blank lines ignored.
internal static class EngineApis
{
    internal static string Path => System.IO.Path.Combine(Gates.GeneratorRoslynParseCensusTests.Root(), "tests", "engine-apis.txt");

    internal static string Text() => File.ReadAllText(Path);

    internal static IReadOnlyList<string> Ids(string text) => text.Split('\n').Select(l => l.Trim())
        .Where(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal)).Select(l => l.Split(';')[0]).ToList();
}
