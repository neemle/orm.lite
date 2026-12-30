using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;
using static Neemle.OrmLite.Tests.MigrateShop;

namespace Neemle.OrmLite.Tests.Unit.Registry;

[Collection(ProcessStateCollection.Name)]
public sealed class MigrateAsyncRegistrationTests : IDisposable
{
    public MigrateAsyncRegistrationTests() => OrmMigrationRegistry.ResetForTests();

    public void Dispose() => OrmMigrationRegistry.ResetForTests();

    [Fact(DisplayName = "the module initializer of a generated assembly registers its contributions under the assembly token")]
    public void A_generated_assembly_registers_itself()
    {
        var model = Built("things", "0100_seed");

        Assert.Equal([model.Token], OrmMigrationRegistry.Tokens);
        Assert.Equal(model.Contributions.Select(c => c.Version), OrmMigrationRegistry.Collect().Select(c => c.Version));
    }

    [Fact(DisplayName = "the same migration version in two registered assemblies is refused by name before anything runs")]
    public async Task A_repeated_version_is_refused()
    {
        Built("things", "0100_seed");
        Built("gadgets", "0100_seed");
        var database = new FakeDatabase();
        await using var db = database.Context();

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => db.MigrateAsync());

        Assert.Contains("'0100_seed'", refused.Message, StringComparison.Ordinal);
        Assert.Empty(database.Executed);
    }

    [Fact(DisplayName = "MigrateAsync with nothing registered says what to reference and how to pass the contributions")]
    public async Task Nothing_registered_is_refused()
    {
        await using var db = new FakeDatabase().Context();

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => db.MigrateAsync());

        Assert.Contains("no generated migrations are registered", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Neemle.OrmLite package", refused.Message, StringComparison.Ordinal);
    }
}
