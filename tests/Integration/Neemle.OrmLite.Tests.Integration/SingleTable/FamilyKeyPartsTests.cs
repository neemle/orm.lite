using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-521 (ORML-297 QA F-H): a single-table family whose root has a composite key of THREE or FOUR parts, on both
// providers. docs/entities.md says a composite key matches every part with AND (2 to 4 parts), and that a family's
// variant addressed with another variant's key, or with only one correct part, reads null, updates nothing and deletes
// no row; the lists are written by hand from those sentences and never captured from a run.
public sealed class FamilyKeyPartsTests
{
    [Theory(DisplayName = "a three-part family key addresses a row by every part and its own variant on a real engine")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_three_part_key_matches_every_part_and_the_variant(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await RootFamilyFixture.RunAsync("ThreePartScenario", engine.Db);

        Assert.Equal(
            [
                "root read: book 2020 x b 300, tape 2020 y t 60",
                "own get: book 2020 x b 300, tape 2020 y t 60",
                "wrong-variant get: none, none",
                "one wrong part: none, none, none",
                "own update: 1",
                "wrong-variant update: 0, root wrong update: 0",
                "one-part update: 0, 0, 0",
                "after the writes: book 2020 x b2 301, tape 2020 y t 60",
                "wrong-variant delete: 0, 0",
                "one-part delete: 0, 0, 0",
                "still: 2",
                "own delete: 1, left: 1 tape 2020 y t 60",
            ],
            lines);
    }

    [Theory(DisplayName = "a four-part family key addresses a row by every part and its own variant on a real engine")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_four_part_key_matches_every_part_and_the_variant(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await RootFamilyFixture.RunAsync("FourPartScenario", engine.Db);

        Assert.Equal(
            [
                "root read: food 5 f 9, tool 6 t 4",
                "own get: food 5 f 9, tool 6 t 4",
                "wrong-variant get: none, none",
                "one wrong part: none, none, none, none",
                "own update: 1",
                "wrong-variant update: 0, root wrong update: 0",
                "one-part update: 0, 0, 0, 0",
                "after the writes: food 5 f2 10, tool 6 t 4",
                "wrong-variant delete: 0, 0",
                "one-part delete: 0, 0, 0, 0",
                "still: 2",
                "own delete: 1, left: 1 tool 6 t 4",
            ],
            lines);
    }
}
