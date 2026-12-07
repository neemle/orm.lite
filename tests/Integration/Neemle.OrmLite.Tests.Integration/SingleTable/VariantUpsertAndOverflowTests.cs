using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-521 (ORML-297 803 NOT TESTED): a variant's upsert with RETURNING and a generated int key past its range on a
// variant insert, on both providers. Only what docs/entities.md states is asserted: a variant's upsert "updates only
// a conflicting row of its own kind", `Query().UpsertAsync` "does not check or advance the version" of a versioned
// family, and an int key past its range fails the insert itself (a driver error, DbException) with no row written and
// no key set on the entity (the delta of ORML-521 pins the type and the key). What no document states (what RETURNING
// yields for a generated key, the exact exception type, the version of an upserted new row) is recorded in the test
// output as "obs:" lines and asserted nowhere.
public sealed class VariantUpsertAndOverflowTests(ITestOutputHelper output)
{
    [Theory(DisplayName = "a versioned family's variant upsert updates only its own kind's row, version unchanged")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_versioned_variant_upsert_keeps_to_its_kind(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await RootFamilyFixture.RunAsync("VersionedUpsertScenario", engine.Db);

        Assert.Equal(
            [
                "own-kind upsert: 1 row m-up 1",
                "memo after: memo m-up a v1",
                "other-variant upsert: no row",
                "memo after the other-variant upsert: memo m-up a v1",
                "rows: 2, notes: 1",
            ],
            Asserted(lines));
    }

    [Theory(DisplayName = "a generated-key family's variant upsert on a unique column updates only its own kind's row")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_generated_key_variant_upsert_keeps_to_its_kind(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await RootFamilyFixture.RunAsync("GeneratedUpsertScenario", engine.Db);

        Assert.Equal(
            [
                "own-kind upsert: 1 row s-up",
                "small after: small s-up 2",
                "other-variant upsert: no row",
                "small after the other-variant upsert: small s-up 2",
                "rows: 2",
            ],
            Asserted(lines));
    }

    [Theory(DisplayName = "a generated int key past its range fails a variant insert and leaves the rows as they were")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task An_int_key_past_its_range_fails_a_variant_insert(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await RootFamilyFixture.RunAsync("OverflowScenario", engine.Db);

        Assert.Equal(
            [
                "overflow insert threw: True",
                "the failure is a DbException: True, the entity's key is unchanged: True",
                "rows: 1, over: 0, earlier: 1",
            ],
            Asserted(lines));
    }

    private List<string> Asserted(IReadOnlyList<string> lines)
    {
        foreach (var line in lines.Where(l => l.StartsWith("obs: ", StringComparison.Ordinal)))
            output.WriteLine(line);
        return lines.Where(l => !l.StartsWith("obs: ", StringComparison.Ordinal)).ToList();
    }
}
