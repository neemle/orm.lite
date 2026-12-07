using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-521 (ORML-297 QA F-G): the root write marks of a single-table family COMBINED, on both providers. Each
// expected list is written by hand from docs/entities.md ("A family's [Version], its generated key and its composite
// key ... apply to every variant": a variant's repository inserts at version 1, its update and delete match every key
// part, its discriminator and the version, and one that matches no row throws OptimisticConcurrencyException and
// changes nothing, whether the version is stale, the key is absent or the key belongs to another variant) and never
// captured from a run.
public sealed class CombinedRootMarksFamilyTests
{
    [Theory(DisplayName = "a root [Version] with a generated long key guards every variant on a real engine")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_version_and_a_generated_key_guard_every_variant(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await RootFamilyFixture.RunAsync("GeneratedVersionScenario", engine.Db);

        Assert.Equal(
            [
                "insert: air v1 key True, road v1 key True",
                "update: air v2, road v2",
                "air get: air a2 3 v2",
                "road get of the air key: none",
                "root get of the air key: air a2 3 v2",
                "stale update: concurrency",
                "stale delete: concurrency",
                "absent update: concurrency",
                "absent delete: concurrency",
                "wrong-variant update: concurrency",
                "wrong-variant root update: concurrency",
                "wrong-variant delete: concurrency",
                "air after the refused writes: air a2 3 v2",
                "road after the refused writes: road r2 5 v2",
                "air delete: ok 1",
                "left: 1, road r2 5 v2",
                "root delete of the road: ok 1",
                "left: 0",
            ],
            lines);
    }

    [Theory(DisplayName = "a root [Version] with a two-part composite key guards every variant on a real engine")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_version_and_a_composite_key_guard_every_variant(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await RootFamilyFixture.RunAsync("CompositeVersionScenario", engine.Db);

        Assert.Equal(
            [
                "insert: debit v1, refund v1",
                "update: debit v2, refund v2",
                "root read: debit 1 d2 500 v2, refund 2 f2 late v2",
                "own get: debit 1 d2 500 v2, refund 2 f2 late v2",
                "wrong-variant get: none, none",
                "one correct part: none, none",
                "stale update: concurrency",
                "stale delete: concurrency",
                "wrong-variant update: concurrency, root wrong update: concurrency",
                "wrong-variant delete: concurrency",
                "one-part update: concurrency, concurrency",
                "one-part delete: concurrency, concurrency",
                "after the refused writes: debit 1 d2 500 v2, refund 2 f2 late v2",
                "debit delete: ok 1, left: 1 refund 2 f2 late v2",
                "root delete of the refund: ok 1, left: 0",
            ],
            lines);
    }

    [Theory(DisplayName = "[Key] and [Version] inherited from an abstract base of the root guard every variant")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Inherited_marks_guard_every_variant(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await RootFamilyFixture.RunAsync("InheritedMarksScenario", engine.Db);

        Assert.Equal(
            [
                "insert: savings v1, checking v1",
                "update: savings v2, checking v2",
                "savings get: savings s2 2 v2",
                "checking get of the savings key: none",
                "root get of the savings key: savings s2 2 v2",
                "stale update: concurrency",
                "stale delete: concurrency",
                "absent update: concurrency",
                "absent delete: concurrency",
                "wrong-variant update: concurrency",
                "wrong-variant root update: concurrency",
                "wrong-variant delete: concurrency",
                "savings after the refused writes: savings s2 2 v2",
                "checking after the refused writes: checking c2 7 v2",
                "savings delete: ok 1",
                "left: 1, checking c2 7 v2",
                "root delete of the checking: ok 1",
                "left: 0",
            ],
            lines);
    }

    [Theory(DisplayName = "a root string [Key] with a [Version] guards every variant on a real engine")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_string_key_and_a_version_guard_every_variant(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await RootFamilyFixture.RunAsync("StringKeyVersionScenario", engine.Db);

        Assert.Equal(
            [
                "insert: gold v1, silver v1",
                "update: gold v2, silver v2",
                "gold get: gold g2 3 v2",
                "silver get of the gold key: none",
                "root get of the gold key: gold g2 3 v2",
                "stale update: concurrency",
                "stale delete: concurrency",
                "absent update: concurrency",
                "absent delete: concurrency",
                "wrong-variant update: concurrency",
                "wrong-variant root update: concurrency",
                "wrong-variant delete: concurrency",
                "gold after the refused writes: gold g2 3 v2",
                "silver after the refused writes: silver s2 m v2",
                "gold delete: ok 1",
                "left: 1, silver s2 m v2",
                "root delete of the silver: ok 1",
                "left: 0",
            ],
            lines);
    }
}
