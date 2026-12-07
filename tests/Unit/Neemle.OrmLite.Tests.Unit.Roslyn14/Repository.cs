namespace Neemle.OrmLite.Tests.Unit.Roslyn14;

// The checkout root, found from the test host's folder by the solution file (the Unit project has its own such locator).
internal static class Repository
{
    internal static string Root { get; } = Locate();

    private static string Locate()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
        throw new DirectoryNotFoundException("Neemle.OrmLite.slnx not found above " + AppContext.BaseDirectory);
    }
}
