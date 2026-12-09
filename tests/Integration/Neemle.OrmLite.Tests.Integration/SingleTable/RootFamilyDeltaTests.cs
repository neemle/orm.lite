using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-521 (delta after the s803 review F-1 to F-5, F-7 and F-8), on both providers. The expected lists are written by
// hand from docs/entities.md and never captured from a run: a family's update and delete match every key part, the
// discriminator and the version, and one that matches no row throws OptimisticConcurrencyException and changes nothing
// (the entity keeps the version it carried: only a success "sets the next version"), through the root as through a
// variant; a composite key's UpdateAsync "return[s] the affected row count"; "the baseline creates one PRIMARY KEY",
// and "a duplicate key fails with the driver's own constraint error"; the root's Row<T> writes "are refused"; a
// variant's "upsert and bulk insert write its discriminator". What no document states (the version a new row gets
// from an upsert or a bulk insert) is an "obs:" line, recorded in the test output and asserted nowhere.
public sealed class RootFamilyDeltaTests(ITestOutputHelper output)
{
    private const string Stale = "concurrency, through the root concurrency, entities v1 v1";

    [Theory(DisplayName = "a root's stale update and delete are refused, and a refused entity keeps its version")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_root_write_with_a_stale_version_is_refused(string provider)
    {
        var lines = await RunAsync("RootStaleScenario", provider);

        Assert.Equal(
            [
                "parcel root stale update: concurrency, entity v1",
                "parcel root stale delete: concurrency, of the air row: concurrency",
                "parcel variant stale update: concurrency, entity v1",
                "parcel wrong-variant update: concurrency, entity v2",
                "parcel rows after: air a2 v2, road r2 v2, count 2",
                "ledger update counts: debit 1, refund through the root 1, versions v2 v2",
                "ledger root stale update: concurrency, entity v1",
                "ledger root stale delete: concurrency, of the debit row: concurrency",
                "ledger variant stale update: concurrency, entity v1",
                "ledger wrong-variant update: concurrency, entity v2",
                "ledger rows after: debit d2 v2, refund f2 v2, count 2",
                "account root stale update: concurrency, entity v1",
                "account root stale delete: concurrency, of the savings row: concurrency",
                "account variant stale update: concurrency, entity v1",
                "account wrong-variant update: concurrency, entity v2",
                "account rows after: savings s2 v2, checking c2 v2, count 2",
                "badge root stale update: concurrency, entity v1",
                "badge root stale delete: concurrency, of the gold row: concurrency",
                "badge variant stale update: concurrency, entity v1",
                "badge wrong-variant update: concurrency, entity v2",
                "badge near keys: none, none, none, none",
                "badge rows after: gold g2 v2, silver s2 v2, count 2",
            ],
            lines);
    }

    [Theory(DisplayName = "a duplicate composite key written through another variant is a unique violation")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_duplicate_composite_key_is_a_unique_violation(string provider)
    {
        var lines = await RunAsync("DuplicateKeyScenario", provider);

        Assert.Equal(
            [
                "two parts: other variant Unique, same variant Unique, other number written, "
                    + "other tenant written, rows 3",
                "three parts: other variant Unique, same variant Unique, other code written, rows 2",
                "four parts: other variant Unique, same variant Unique, other sequence written, rows 2",
                "two parts with a version: other variant Unique, other number written, rows 2",
            ],
            lines);
    }

    [Theory(DisplayName = "a family root's Row<T> upsert and bulk insert are refused and write nothing")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_root_row_writes_are_refused(string provider)
    {
        var lines = await RunAsync("RootRowRefusalScenario", provider);

        Assert.Equal(
            [
                "versioned root upsert of a new key: refused",
                "versioned root upsert of an existing key: refused",
                "versioned root bulk insert: refused",
                "versioned rows: 2, memo m",
                "generated-key root upsert: refused",
                "generated-key root bulk insert: refused",
                "generated-key rows: 1",
            ],
            lines);
    }

    [Theory(DisplayName = "a variant's upsert INSERT path and bulk insert write its discriminator")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_variant_upsert_insert_and_bulk_insert_write_the_discriminator(string provider)
    {
        var lines = await RunAsync("VariantInsertPathScenario", provider);

        Assert.Equal(
            [
                "versioned upsert insert: memo f z (as memo found, as note none)",
                "versioned bulk insert: 2 memos and 1 note written",
                "versioned bulk rows: memo b1 y (as memo found, as note none); "
                    + "memo b2 x (as memo found, as note none); note n1 2 (as memo none, as note found)",
                "versioned counts: memos 3, notes 1, all 4",
                "obs",
                "generated-key upsert insert and bulk insert: small 1, large 2 (2 bulk), all 3, "
                    + "kinds RackSmall,RackLarge,RackLarge",
                "generated-key upserted row: small 1, large 0",
            ],
            lines);
    }

    [Theory(DisplayName = "a root [Version] with a three-part composite key guards every variant on a real engine")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_version_and_a_three_part_key_guard_every_variant(string provider)
    {
        var lines = await RunAsync("ThreePartVersionScenario", provider);

        Assert.Equal(
            [
                "insert: book v1, tape v1",
                "update: book 1 v2, tape through the root 1 v2",
                "reads: book x b2 300 v2, book x b2 300 v2, none",
                "stale update: " + Stale,
                "stale delete: concurrency, through the root concurrency",
                "wrong-variant update: concurrency, through the root concurrency, entity v2",
                "wrong-variant delete: concurrency",
                "one-part update: concurrency, concurrency, concurrency",
                "one-part delete: concurrency, concurrency, concurrency",
                "after the refused writes: book x b2 300 v2, tape y t2 60 v2",
                "duplicate key: other variant Unique, same variant Unique",
                "own delete: ok 1, left: 1 tape y t2 60 v2",
                "root delete of the tape: ok 1, left: 0",
            ],
            lines);
    }

    [Theory(DisplayName = "a root [Version] with a four-part composite key guards every variant on a real engine")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_version_and_a_four_part_key_guard_every_variant(string provider)
    {
        var lines = await RunAsync("FourPartVersionScenario", provider);

        Assert.Equal(
            [
                "insert: food v1, tool v1",
                "update: food 1 v2, tool through the root 1 v2",
                "reads: food 5 f2 9 v2, food 5 f2 9 v2, none",
                "stale update: " + Stale,
                "stale delete: concurrency, through the root concurrency",
                "wrong-variant update: concurrency, through the root concurrency, entity v2",
                "wrong-variant delete: concurrency",
                "one-part update: concurrency, concurrency, concurrency, concurrency",
                "one-part delete: concurrency, concurrency, concurrency, concurrency",
                "after the refused writes: food 5 f2 9 v2, tool 6 t2 4 v2",
                "duplicate key: other variant Unique, same variant Unique",
                "own delete: ok 1, left: 1 tool 6 t2 4 v2",
                "root delete of the tool: ok 1, left: 0",
            ],
            lines);
    }

    [Theory(DisplayName = "a [Version] with a composite key inherited against its Order guards every variant")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_version_and_an_inherited_composite_key_guard_every_variant(string provider)
    {
        var lines = await RunAsync("InheritedCompositeVersionScenario", provider);

        Assert.Equal(
            [
                "insert: memo v1, note v1",
                "update: memo 1 v2, note through the root 1 v2",
                "reads: memo 1 m2 a v2, memo 1 m2 a v2, none",
                "stale update: " + Stale,
                "stale delete: concurrency, through the root concurrency",
                "wrong-variant update: concurrency, through the root concurrency, entity v2",
                "wrong-variant delete: concurrency",
                "one-part update: concurrency, concurrency",
                "one-part delete: concurrency, concurrency",
                "after the refused writes: memo 1 m2 a v2, note 2 n2 3 v2",
                "duplicate key: other variant Unique, same variant Unique",
                "own delete: ok 1, left: 1 note 2 n2 3 v2",
                "root delete of the note: ok 1, left: 0",
            ],
            lines);
    }

    [Theory(DisplayName = "a root [Version] with a generated INT key guards every variant on a real engine")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_version_and_a_generated_int_key_guard_every_variant(string provider)
    {
        var lines = await RunAsync("IntGeneratedVersionScenario", provider);

        Assert.Equal(
            [
                "insert: red v1 key True, blue v1 key True, distinct True",
                "update: red v2, blue v2",
                "reads: red r2 1 v2, blue b2 4 v2, wrong none",
                "stale update: " + Stale,
                "stale delete: concurrency, through the root concurrency",
                "wrong-variant update: concurrency, through the root concurrency, entity v2",
                "wrong-variant delete: concurrency",
                "absent: concurrency, concurrency",
                "after the refused writes: red r2 1 v2, blue b2 4 v2",
                "own delete: ok 1, left: 1 blue b2 4 v2",
                "root delete of the blue: ok 1, left: 0",
            ],
            lines);
    }

    private async Task<List<string>> RunAsync(string scenario, string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);
        var lines = await RootFamilyFixture.RunAsync(scenario, engine.Db);
        foreach (var line in lines.Where(l => l.StartsWith("obs: ", StringComparison.Ordinal)))
            output.WriteLine(line);

        // An observation stays a place-holder in the list ("obs"), so a documented line that is mis-prefixed
        // does not vanish from the comparison.
        return lines.Select(l => l.StartsWith("obs: ", StringComparison.Ordinal) ? "obs" : l).ToList();
    }
}
