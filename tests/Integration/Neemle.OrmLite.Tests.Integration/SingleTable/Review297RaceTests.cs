using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// REVIEWER SOURCE (ORML-297, FULL, round 2). The memoized MappingGenerator.Load is shared by RootFamilyFixture's three test
// classes. xUnit runs test classes in parallel unless a thread cap says otherwise (CI names one; a plain `dotnet test` does not).
// Claim: concurrent Load() calls on one generator return ONE assembly and run the fixture's module constructor once.
public sealed class Review297RaceTests
{
    [Fact(DisplayName = "R2 concurrent Load() calls on one MappingGenerator yield one assembly")]
    public async Task Concurrent_loads_yield_one_assembly()
    {
        var generator = MappingGenerator.Run(
            "[SingleTable(\"r297_race\", \"kind\")] public abstract class RaceRoot { [Key] public Guid Id { get; set; } } "
            + "[Variant(\"a\")] public sealed class RaceA : RaceRoot { public string Text { get; set; } = \"\"; }");
        using var barrier = new Barrier(3);

        var tasks = Enumerable.Range(0, 3).Select(_ => Task.Factory.StartNew(() =>
        {
            barrier.SignalAndWait();
            return generator.Load();
        }, TaskCreationOptions.LongRunning)).ToArray();
        var loaded = await Task.WhenAll(tasks);

        var distinct = loaded.Distinct().Count();
        Assert.True(distinct == 1, "3 concurrent Load() calls returned " + distinct + " distinct assemblies");
    }
}
