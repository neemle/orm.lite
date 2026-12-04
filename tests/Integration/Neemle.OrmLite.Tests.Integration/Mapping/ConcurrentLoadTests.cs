using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Mapping;

// ORML-297 (section 803 FULL, round 2): MappingGenerator.Load is memoized and shared by the three root write shape classes through
// RootFamilyFixture. xUnit runs test classes in parallel unless a run caps its threads (CI does, a plain `dotnet test` does not),
// so concurrent loads of one generator must return ONE assembly and run the fixture's module constructor once: every extra load
// adds migration history entries to the shared engine database, which the schema diff recipe lists with a size limit.
// This class reads the history of its own SQLite database before and after the loads (the Integration tier's engine
// requirement, ORML-320): the fixture here maps no entity, so the history stays as it was; the assertion that carries the
// concurrency property is the single assembly.
public sealed class ConcurrentLoadTests(SqliteEngine engine) : IClassFixture<SqliteEngine>
{
    [Fact(DisplayName = "concurrent Load() calls on one MappingGenerator yield one assembly")]
    public async Task Concurrent_loads_yield_one_assembly()
    {
        // A fixture with no mapped entity: it is emitted and loaded like any other but registers no migration, so this test
        // adds nothing to the history of the shared engine database that it is about.
        var historyBefore = await engine.ScalarAsync("SELECT count(*) FROM schema_migrations");
        var generator = MappingGenerator.Run("public sealed class RacePlain { public int N { get; set; } }");
        using var barrier = new Barrier(3);

        var loaded = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Factory.StartNew(() =>
        {
            barrier.SignalAndWait();
            return generator.Load();
        }, TaskCreationOptions.LongRunning)));

        Assert.Single(loaded.Distinct());
        Assert.Same(loaded[0], generator.Load());
        // the property this guards, read on the engine database: loading adds no migration history entry (ORML-320)
        Assert.Equal(historyBefore, await engine.ScalarAsync("SELECT count(*) FROM schema_migrations"));
    }
}
