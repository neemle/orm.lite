using System.Reflection;
using Neemle.OrmLite.Tests.Orphans;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Orphans;

[Collection("Graph")]
public sealed class OrphanGeneratedSafetyRegistrationTests
{
    private static readonly Lazy<Assembly> Compiled = new(Load);

    [Fact(DisplayName = "[UC-007][SEC-113-01] custom scalar accessors keep ordinary metadata without orphan admission")]
    public void A_custom_scalar_accessor_is_not_registered_for_orphans()
    {
        var type = Entity("CustomScalar");
        Assert.NotNull(OrmMeta.ReadDescriptor(type));
        Assert.Contains("name", OrmMeta.Get(type).Columns);
        Assert.False(OrphanModel.CurrentForRead(type));
        Unread();
    }

    [Theory(DisplayName = "[UC-007][AC-113-04] valid physical owner FKs do not authorize unsafe or custom collection navigation")]
    [InlineData("CustomNavigation", "CustomChild")]
    [InlineData("CustomCollection", "CollectionChild")]
    public void Unsafe_navigation_accessors_cannot_resolve_owned_collections(string parentName, string childName)
    {
        var parent = Entity(parentName); var child = Entity(childName);
        var foreign = Assert.Single(OrmMeta.ReadDescriptor(child)!.ForeignKeys);
        Assert.Equal("parent_id", foreign.LocalColumn);
        Assert.Equal(OrmMeta.ReadDescriptor(parent)!.Table, foreign.Target.Table);
        var failure = Assert.Throws<OrphanException>(() => OrphanModel.Resolve(parent, child, "Children"));
        Assert.Equal(OrphanError.UnsupportedMapping, failure.Error);
        Assert.Equal(OrphanOutcome.NotStarted, failure.Outcome);
        Unread();
    }

    [Fact(DisplayName = "[UC-007][AC-113-04] implicit record scalar properties and a safe List retain generated registration")]
    public void Implicit_record_properties_have_a_complete_physical_payload()
    {
        var parent = Entity("RecordParent"); var child = Entity("RecordChild");
        var binding = OrphanModel.Resolve(parent, child, "Children");
        var id = new Guid(23, 0, 0, new byte[8]); var owner = new Guid(24, 0, 0, new byte[8]);
        var instance = Activator.CreateInstance(child, id, owner, "record")!;
        Assert.Equal(id, binding.Child.Key(instance));
        Assert.Equal([id, owner, "record"], binding.Child.Values(instance));
        Unread();
    }

    private static Assembly Load()
    {
        var model = GeneratedModel.Of(MappingGenerator.WithGlobal("", OrphanSafetySource.Source).Output);
        var registered = OrmMigrationRegistry.Tokens;
        model.RunModuleInitializer();
        if (!registered.Contains(model.Token)) OrmMigrationRegistry.Register(model.Token, static () => []);
        return model.Class("CustomScalarOrm").Assembly;
    }

    private static Type Entity(string name) => Compiled.Value.GetType("OrphanSafetyConsumer." + name, true)!;

    private static void Unread()
    {
        var witness = Entity("Witness");
        Assert.Equal(0, witness.GetField("Scalar")!.GetValue(null));
        Assert.Equal(0, witness.GetField("Navigation")!.GetValue(null));
    }
}
