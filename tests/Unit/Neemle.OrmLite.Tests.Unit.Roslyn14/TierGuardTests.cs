namespace Neemle.OrmLite.Tests.Unit.Roslyn14;

/// <summary> process:test-tiers: this assembly is a Unit-tier project and reaches no database engine. A test that
/// used a driver type would make it reference the driver, so the reference list is the guard (the same guard as the
/// Unit project's). A reference list reads only what this assembly names itself, though, and a project reference to
/// a provider (for example src/Sqlite) puts the driver on the runtime set that every consumer compile of this
/// harness is handed (ConsumerCompilation reads TRUSTED_PLATFORM_ASSEMBLIES) without any code of this assembly
/// naming it, so the runtime set is judged too (ORML-356, post-DEV verification finding P1). </summary>
public sealed class TierGuardTests
{
    // the drivers, by assembly name or name prefix
    private static readonly string[] Drivers = ["Npgsql", "Microsoft.Data.Sqlite", "SQLitePCLRaw"];

    // the assemblies of this repository that the harness may load: the Runtime project (its one project reference), the
    // JsonLite package that the Runtime project uses, and the harness itself. A provider, the SQL builder and the
    // generator are none of them.
    private static readonly string[] OwnAssemblies =
        ["Neemle.OrmLite.Runtime", "Neemle.JsonLite.Runtime", "Neemle.OrmLite.Tests.Unit.Roslyn14"];

    [Theory(DisplayName = "the Roslyn 4.14 harness references no database driver")]
    [InlineData("Npgsql")]
    [InlineData("Microsoft.Data.Sqlite")]
    [InlineData("SQLitePCLRaw.core")]
    public void No_driver_is_referenced(string driver) =>
        Assert.DoesNotContain(typeof(TierGuardTests).Assembly.GetReferencedAssemblies(), a => a.Name == driver);

    [Fact(DisplayName = "the runtime set of the Roslyn 4.14 harness holds no database driver, however it got there")]
    public void The_runtime_set_holds_no_driver()
    {
        var drivers = RuntimeSet().Where(n => Drivers.Any(d => n.StartsWith(d, StringComparison.Ordinal))).ToArray();

        Assert.True(drivers.Length == 0, "the runtime set of this harness holds a driver: " + string.Join(", ", drivers));
    }

    [Fact(DisplayName = "the runtime set of the Roslyn 4.14 harness holds the Runtime project and no other project of the product")]
    public void The_runtime_set_holds_no_other_product_assembly()
    {
        var set = RuntimeSet();
        var others = set.Where(n => n.StartsWith("Neemle.", StringComparison.Ordinal))
            .Except(OwnAssemblies, StringComparer.Ordinal).ToArray();

        Assert.True(others.Length == 0, "the runtime set of this harness holds more than the Runtime project: " + string.Join(", ", others));
        Assert.Contains("Neemle.OrmLite.Runtime", set);
    }

    // the assembly names of the runtime set: the list the host hands to the runtime and that ConsumerCompilation hands on
    private static IReadOnlyList<string> RuntimeSet() =>
        (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .ToArray();
}
