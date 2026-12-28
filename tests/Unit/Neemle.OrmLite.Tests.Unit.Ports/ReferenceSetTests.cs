using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Ports;

public sealed class ReferenceSetTests
{
    private static readonly string[] Drivers = ["Npgsql", "Microsoft.Data.Sqlite", "SQLitePCLRaw"];

    private static readonly string[] Allowed =
        ["Neemle.OrmLite.Runtime", "Neemle.OrmLite.Sql", "Neemle.JsonLite.Runtime", "Neemle.OrmLite.Tests.Unit.Ports"];

    private static string[] Offenders(IEnumerable<string> assemblies) =>
        assemblies.Where(n => Drivers.Any(d => n.StartsWith(d, StringComparison.Ordinal))
            || (n.StartsWith("Neemle.", StringComparison.Ordinal) && !Allowed.Contains(n))).ToArray();

    private static string[] Referenced() =>
        typeof(ReferenceSetTests).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();

    private static string[] RuntimeSet() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(Path.GetFileNameWithoutExtension)
            .ToArray();

    [Fact(DisplayName = "the ports project references no shipped provider and no database driver")]
    public void No_provider_and_no_driver_is_referenced()
    {
        var referenced = Referenced();

        Assert.Empty(Offenders(referenced));
        Assert.Contains("Neemle.OrmLite.Runtime", referenced);
        Assert.Contains("Neemle.OrmLite.Sql", referenced);
    }

    [Fact(DisplayName = "the runtime set of the ports project holds no shipped provider and no database driver")]
    public void No_provider_and_no_driver_is_in_the_runtime_set()
    {
        var set = RuntimeSet();

        Assert.Empty(Offenders(set));
        Assert.Contains("Neemle.OrmLite.Runtime", set);
        Assert.Contains("Neemle.OrmLite.Sql", set);
    }

    [Theory(DisplayName = "a planted provider or driver among the references is refused")]
    [InlineData("Neemle.OrmLite.Sqlite")]
    [InlineData("Neemle.OrmLite.Postgres")]
    [InlineData("Neemle.OrmLite.Generator")]
    [InlineData("Microsoft.Data.Sqlite")]
    [InlineData("Npgsql")]
    [InlineData("SQLitePCLRaw.core")]
    public void A_planted_provider_or_driver_is_refused(string planted) =>
        Assert.Equal([planted], Offenders([.. Referenced(), planted]));
}
