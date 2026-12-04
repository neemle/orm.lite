namespace Neemle.OrmLite.Tests.Integration.Purity;

// tests/engine-apis.txt of ORML-318, read as the BannedSymbols file it is: one "<documentation id>;<message>" per line,
// // comments and blank lines ignored. This tier holds no list of its own.
internal static class EngineApis
{
    internal static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
        throw new InvalidOperationException("Neemle.OrmLite.slnx not found above the test assembly");
    }

    internal static IReadOnlyList<string> Ids() => File.ReadAllLines(Path.Combine(Root(), "tests", "engine-apis.txt"))
        .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal))
        .Select(l => l.Split(';')[0]).ToList();
}
