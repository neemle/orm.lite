using System.Reflection;
using System.Runtime.CompilerServices;
using Neemle.OrmLite.Tests.Orphans;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Orphans;

[Collection("Graph")]
public sealed class SqliteOrphanGeneratedBindingTests
{
    [Fact(DisplayName = "[UC-007][AC-113-04][SEC-113-01] an SDK-compiled nullable owned FK resolves a typed collection")]
    public async Task An_sdk_compiled_nullable_owner_fk_has_a_registered_relation()
    {
        var assembly = await SdkFixtureCompiler.CompileFixture(OrphanConsumerSource.Source, "OrphanConsumerFixture");
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        FixtureRegistrations.Forget(assembly);
        var consumer = assembly.GetType("OrphanConsumerFixture.Consumer", true)!;
        var parent = assembly.GetType("OrphanConsumerFixture.Parent", true)!;
        var child = assembly.GetType("OrphanConsumerFixture.Child", true)!;

        var token = consumer.GetMethod("Relation")!.Invoke(null, null)!;

        Assert.Equal(typeof(OwnedCollection<,,,>), token.GetType().GetGenericTypeDefinition());
        Assert.Equal([parent, child, typeof(Guid), typeof(Guid)], token.GetType().GetGenericArguments());
        Assert.Empty(token.GetType().GetConstructors());
        Assert.True(token.GetType().IsSealed);
        Assert.Equal("orphan_parent", Descriptor(assembly, "Parent").Table);
        var owned = Descriptor(assembly, "Child");
        Assert.Equal("orphan_child", owned.Table);
        Assert.Equal("parent_id", Assert.Single(owned.ForeignKeys).LocalColumn);
        Assert.True(Assert.Single(owned.Columns, column => column.Column == "parent_id").Nullable);
        var made = consumer.GetMethod("NewChild")!.Invoke(null, null)!;
        Assert.Equal(new Guid(113, 0, 0, new byte[8]), child.GetProperty("Id")!.GetValue(made));
        Assert.Equal(new Guid(7, 0, 0, new byte[8]), child.GetProperty("ParentId")!.GetValue(made));
        Assert.Equal("child", child.GetProperty("Name")!.GetValue(made));
    }

    private static EntityDescriptor Descriptor(Assembly assembly, string name) => (EntityDescriptor)assembly
        .GetType("Neemle.OrmLite.Generated." + name + "Orm", true)!.GetField("Descriptor")!.GetValue(null)!;
}
