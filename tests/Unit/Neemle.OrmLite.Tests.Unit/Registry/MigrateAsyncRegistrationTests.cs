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
}
