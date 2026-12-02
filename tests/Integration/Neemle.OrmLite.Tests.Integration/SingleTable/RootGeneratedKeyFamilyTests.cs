using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-297 (ORML-476, leaf B2): a [SingleTable] root's [Key, DatabaseGenerated] key is the generated key of every variant, for an
// int and a long key, on both providers. The key is never supplied, is set on the entity, and the discriminator is still
// written; an UNVERSIONED family addressed through the WRONG variant reads null, changes no row on update (a sole key's UpdateAsync
// returns no count) and deletes 0 rows.
public sealed class RootGeneratedKeyFamilyTests
{
    [Theory(DisplayName = "a family root's generated int or long key is generated for every variant on a real engine, and a wrong-variant key reads null and changes no row")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_root_generated_key_serves_every_variant(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await RootFamilyFixture.RunAsync("GeneratedKeyScenario", engine.Db);

        Assert.Equal(
            [
                "long keys: True, True",
                "long root read: bug b1 2, chore c1 5",
                "long own get: bug b1 2, wrong get: none",
                "long own update: bug b2 2",
                "long after the wrong-variant updates: bug b2 2",
                "long wrong delete: 0, still: bug b2 2",
                "long own delete: 1, left: 1 chore c1 5",
                "int keys: True, True",
                "int root read: red r1 1, blue u1 4",
                "int own get: red r1 1, wrong get: none",
                "int own update: red r2 1",
                "int after the wrong-variant updates: red r2 1",
                "int wrong delete: 0, still: red r2 1",
                "int own delete: 1, left: 1 blue u1 4",
            ],
            lines);
    }
}
