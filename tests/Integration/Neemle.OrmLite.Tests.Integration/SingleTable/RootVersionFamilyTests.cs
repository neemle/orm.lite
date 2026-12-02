using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-297 (ORML-475, leaf B1): a [SingleTable] root's [Version] is the row version of every variant, on both providers.
// A write of a versioned family that matches no row (a stale version, an absent key, or the key addressed through the
// WRONG variant) throws OptimisticConcurrencyException and changes nothing; a read through the wrong variant is null.
public sealed class RootVersionFamilyTests
{
    [Theory(DisplayName = "a family root's [Version] guards every variant on a real engine: stale, absent and wrong-variant writes throw and change nothing")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_root_version_guards_every_variant(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await RootFamilyFixture.RunAsync("VersionScenario", engine.Db);

        Assert.Equal(
            [
                "insert: memo v1, note v1",
                "update: memo v2, note v2",
                "memo get: memo m2 a v2",
                "note get of the memo key: none",
                "root get of the memo key: memo m2 a v2",
                "stale update: concurrency",
                "stale delete: concurrency",
                "absent update: concurrency",
                "absent delete: concurrency",
                "wrong-variant update: concurrency",
                "wrong-variant root update: concurrency",
                "wrong-variant delete: concurrency",
                "memo after the refused writes: memo m2 a v2",
                "note after the refused writes: note n2 3 v2",
                "memo delete: ok 1",
                "left: 1, note n2 3 v2",
                "root delete of the note: ok 1",
                "left: 0",
            ],
            lines);
    }
}
