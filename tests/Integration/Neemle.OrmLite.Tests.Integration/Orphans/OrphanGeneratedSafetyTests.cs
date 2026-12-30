using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Orphans;

[Collection("Graph")]
public sealed class OrphanGeneratedSafetyTests
{
    [Theory(DisplayName = "[UC-007][SEC-113-01] SDK C#13 custom and partial scalar accessors keep ordinary metadata without orphan admission")]
    [InlineData("PartialScalar")] [InlineData("CustomScalar")]
    public async Task Unsafe_scalar_accessors_are_not_registered_or_evaluated(string name)
    {
        var assembly = await Bootstrap();
        var type = Entity(assembly, name);
        var descriptor = Descriptor(assembly, name);
        Assert.Contains("name", OrmMeta.Get(type).Columns);
        Unread(assembly);
        await using var database = await OrphanReadDatabase.Open();
        await using var connection = await database.Context.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        var table = descriptor.Table;
        command.CommandText = "CREATE TABLE " + table + "(id TEXT PRIMARY KEY,name TEXT NOT NULL)";
        await command.ExecuteNonQueryAsync();
        var instance = Activator.CreateInstance(type)!;
        type.GetProperty("Id")!.SetValue(instance, new Guid(31, 0, 0, new byte[8]));
        try
        {
            var orm = assembly.GetType("Neemle.OrmLite.Generated." + name + "Orm", true)!;
            await (Task)orm.GetMethod("InsertAsync", [typeof(OrmContext), type])!.Invoke(null,
                [database.Context, instance])!;
            command.CommandText = "SELECT name FROM " + table;
            Assert.Equal(name == "PartialScalar" ? "partial" : "custom", await command.ExecuteScalarAsync());
            Assert.Equal(1, Entity(assembly, "Witness").GetField("Scalar")!.GetValue(null));
            typeof(OrphanGeneratedSafetyTests).GetMethod(nameof(BindFirst), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(type).Invoke(null, BindingFlags.DoNotWrapExceptions, null, [descriptor], null);
        }
        finally { Entity(assembly, "Witness").GetField("Scalar")!.SetValue(null, 0); }
    }

    [Theory(DisplayName = "[UC-007][AC-113-04] valid physical owner FKs do not authorize unsafe or custom collection navigation")]
    [InlineData("PartialNavigation", "PartialChild")]
    [InlineData("CustomNavigation", "CustomChild")]
    [InlineData("CustomCollection", "CollectionChild")]
    public async Task Unsafe_navigation_accessors_cannot_resolve_owned_collections(string parentName, string childName)
    {
        var assembly = await Bootstrap();
        var parent = Entity(assembly, parentName); var child = Entity(assembly, childName);
        var foreign = Assert.Single(Descriptor(assembly, childName).ForeignKeys);
        Assert.Equal("parent_id", foreign.LocalColumn);
        Assert.Equal(Descriptor(assembly, parentName).Table, foreign.Target.Table);
        var failure = Assert.Throws<OrphanException>(() => Relation(parent, child));
        Assert.Equal(OrphanError.UnsupportedMapping, failure.Error);
        Assert.Equal(OrphanOutcome.NotStarted, failure.Outcome);
        Unread(assembly);
    }

    [Fact(DisplayName = "[UC-007][AC-113-04] implicit record scalar properties and a safe List retain generated registration")]
    public async Task Implicit_record_properties_have_a_complete_physical_payload()
    {
        var assembly = await Bootstrap();
        var parent = Entity(assembly, "RecordParent"); var child = Entity(assembly, "RecordChild");
        Assert.NotNull(Relation(parent, child));
        Unread(assembly);
    }

    private static async Task<Assembly> Bootstrap()
    {
        var assembly = await OrphanSafetyFixture.Compiled.Value;
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        FixtureRegistrations.Forget(assembly);
        return assembly;
    }

    private static EntityDescriptor Descriptor(Assembly assembly, string name) => (EntityDescriptor)assembly
        .GetType("Neemle.OrmLite.Generated." + name + "Orm", true)!.GetField("Descriptor")!.GetValue(null)!;

    private static object? Relation(Type parent, Type child) => typeof(OrphanCollections)
        .GetMethod(nameof(OrphanCollections.Relation))!.MakeGenericMethod(parent, child, typeof(Guid), typeof(Guid))
        .Invoke(null, BindingFlags.DoNotWrapExceptions, null, ["Children"], null);

    private static void BindFirst<T>(EntityDescriptor descriptor) where T : class =>
        OrphanModel.RegisterEntity(new OrphanEntityBinding<T, Guid>(descriptor, static _ => [], static _ => Guid.Empty));

    private static Type Entity(Assembly assembly, string name) => assembly.GetType("OrphanSafetyConsumer." + name, true)!;
    private static void Unread(Assembly assembly)
    {
        var witness = Entity(assembly, "Witness");
        Assert.Equal(0, witness.GetField("Scalar")!.GetValue(null));
        Assert.Equal(0, witness.GetField("Navigation")!.GetValue(null));
    }
}
