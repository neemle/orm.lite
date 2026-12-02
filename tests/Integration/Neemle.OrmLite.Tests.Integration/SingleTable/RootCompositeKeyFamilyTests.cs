using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-297 (ORML-477, leaf B3): a [SingleTable] root's two-part composite key is the composite key of every variant, on both
// providers. The same two key parts addressed through the WRONG variant read null and update and delete 0 rows, and a call
// with only one correct part touches nothing.
public sealed class RootCompositeKeyFamilyTests
{
    [Theory(DisplayName = "a family root's two-part composite key serves every variant on a real engine, and the same parts through the wrong variant touch nothing")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_root_composite_key_serves_every_variant(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await RootFamilyFixture.RunAsync("CompositeKeyScenario", engine.Db);

        Assert.Equal(
            [
                "root read: charge 1 c 500, credit 2 k late",
                "own get: charge 1 c 500, credit 2 k late",
                "wrong-variant get: none, none",
                "one correct part: none, none",
                "own update: 1",
                "wrong-variant update: 0, root wrong update: 0",
                "one-part update: 0, 0",
                "after the writes: charge 1 c2 600, credit 2 k late",
                "wrong-variant delete: 0, 0",
                "one-part delete: 0, 0",
                "still: 2",
                "own delete: 1, left: 1 credit 2 k late",
            ],
            lines);
    }
}
