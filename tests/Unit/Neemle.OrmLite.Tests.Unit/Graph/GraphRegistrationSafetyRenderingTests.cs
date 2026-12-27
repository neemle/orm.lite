using Xunit;
using Neemle.OrmLite.Tests.Graph;

namespace Neemle.OrmLite.Tests.Unit.Graph;

[Collection("Graph")]
public sealed class GraphRegistrationSafetyRenderingTests
{
    [Fact(DisplayName = "[AC-108-05] repeated reference/collection/link registrations retain one exact contract")]
    public void Equivalent_full_registration_is_idempotent_and_each_changed_contract_is_refused()
    {
        GraphDomain.Register();
        GraphModel.Register(SdetRegistrationBindings.Create());
        var original = GraphModel.Find(typeof(SdetRegistryRow));
        GraphModel.Register(SdetRegistrationBindings.Create());
        Assert.Same(original, GraphModel.Find(typeof(SdetRegistryRow)));
        for (var variant = 1; variant <= 11; variant++)
        {
            var error = Assert.Throws<GraphRequestException>(() =>
                GraphModel.Register(SdetRegistrationBindings.Create(variant)));
            Assert.Equal(GraphRequestError.ConflictingBinding, error.Error);
            Assert.Same(original, GraphModel.Find(typeof(SdetRegistryRow)));
        }
        Assert.Equal(3, original.Navigations.Count);
        GraphModel.Register(SdetRegistrationBindings.Late());
        Assert.NotNull(GraphModel.Find(typeof(SdetLateRegistryRow)));
    }
}
