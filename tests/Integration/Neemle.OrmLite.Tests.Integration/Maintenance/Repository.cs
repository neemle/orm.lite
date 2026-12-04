namespace Neemle.OrmLite.Tests.Integration.Maintenance;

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
