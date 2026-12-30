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
        var owner = new Guid(24, 0, 0, new byte[8]); var id = new Guid(23, 0, 0, new byte[8]);
        await using var database = await OrphanReadDatabase.Open();
        var schema = OrmSchema.Of("orphan_record", Descriptor(assembly, "RecordParent"), Descriptor(assembly, "RecordChild"));
        await database.Context.MigrateAsync(schema.Contributions());
        var orm = assembly.GetType("Neemle.OrmLite.Generated.RecordParentOrm", true)!;
        await (Task)orm.GetMethod("InsertAsync", [typeof(OrmContext), parent])!.Invoke(null,
            [database.Context, Activator.CreateInstance(parent, owner)])!;
        var instance = Activator.CreateInstance(child, id, owner, "record")!;

        var result = await (Task<OrphanResult>)typeof(OrphanGeneratedSafetyTests)
            .GetMethod(nameof(InsertOwnedAsync), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(parent, child)
            .Invoke(null, BindingFlags.DoNotWrapExceptions, null, [database.Context, owner, id, instance], null)!;

        Assert.Equal((OrphanOutcome.Committed, 1), (result.Outcome, result.Inserted));
        await using var connection = await database.Context.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, parent_id, name FROM " + Descriptor(assembly, "RecordChild").Table;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal((id, owner, "record"), (reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2)));
        Assert.False(await reader.ReadAsync());
        Unread(assembly);
    }

    private static async Task<OrphanResult> InsertOwnedAsync<TParent, TChild>(OrmContext context, Guid owner, Guid id, TChild child)
        where TParent : class where TChild : class
    {
        var relation = OrphanCollections.Relation<TParent, TChild, Guid, Guid>("Children");
        await using var replacement = await OrphanCollections.BeginAsync(context, relation, owner,
            new OrphanOptions(new OrphanLimits(20, 20, 20, 20, 400), OrphanMode.Delete));
        return await replacement.ApplyAsync(new OrphanReplacementRequest<TChild, Guid>([id],
            OrphanPresentWrites<TChild>.None.Insert(child)));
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
