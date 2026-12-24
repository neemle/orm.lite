// Provenance (ORML-289, FULL, round 2): reviewer-authored, placed unchanged except this header, the using of the Nodes namespace and the Assert.Single filter form the xUnit analyzer requires.
using System.Reflection;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Round two, dimension F: the public members the item announces, checked by reflection. The whole-assembly comparison with the base
// surface is not made here (see the UNABLE notice for F).
public sealed class RoundTwoAnnouncedSurfaceTests
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    [Fact(DisplayName = "InvertedOperatorClass has exactly the two announced members")]
    public void Operator_class_members()
    {
        Assert.Equal(new[] { "JsonPathContainment", "TrigramText" }, Enum.GetNames(typeof(InvertedOperatorClass)));
    }

    [Fact(DisplayName = "Capability gains exactly TypedJsonKeyIndex and InvertedIndex right after StoredFunction; AlterColumn (ORML-282), ExclusiveMaintenance (ORML-141) GeneratedUuid (ORML-285) and OnlineIndex (ORML-598) follow them")]
    public void Capability_tail()
    {
        var names = Enum.GetNames(typeof(Capability));

        Assert.Equal(new[] { "TypedJsonKeyIndex", "InvertedIndex", "AlterColumn", "ExclusiveMaintenance", "GeneratedUuid", "OnlineIndex" }, names.TakeLast(6).ToArray());
        Assert.Equal("StoredFunction", names[names.Length - 7]);
    }

    [Fact(DisplayName = "IndexMethod declares only BTree, Inverted, IsInverted and OperatorClass, with OperatorClass not publicly settable")]
    public void Index_method_members()
    {
        var type = typeof(IndexMethod);

        Assert.Equal(new[] { "BTree", "IsInverted", "OperatorClass" },
            type.GetProperties(Declared).Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(new[] { "Inverted" },
            type.GetMethods(Declared).Where(m => m.IsStatic && !m.IsSpecialName).Select(m => m.Name).ToArray());
        Assert.Equal(new[] { "Equals", "Equals", "GetHashCode", "ToString" },
            type.GetMethods(Declared).Where(m => !m.IsStatic && !m.IsSpecialName).Select(m => m.Name)
                .OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.False(type.GetProperty("OperatorClass")!.GetSetMethod(true)!.IsPublic);
    }

    [Fact(DisplayName = "IndexTerm gains JsonKeyOf, and JsonKey and JsonOrder are internal-init, not constructor parameters")]
    public void Index_term_additions()
    {
        var type = typeof(IndexTerm);

        Assert.Single(type.GetMethods(Declared), m => m.Name == "JsonKeyOf");
        Assert.False(type.GetProperty("JsonKey")!.GetSetMethod(true)!.IsPublic);
        Assert.False(type.GetProperty("JsonOrder")!.GetSetMethod(true)!.IsPublic);
        Assert.True(type.GetMethod("JsonKeyOf")!.GetParameters()[2].IsOptional);
        Assert.Equal(5, type.GetConstructors().Single().GetParameters().Length);
    }

    [Fact(DisplayName = "CreateIndex gains an init-only Method property and no constructor parameter")]
    public void Create_index_addition()
    {
        var type = typeof(CreateIndex);

        Assert.NotNull(type.GetProperty("Method")!.GetSetMethod());
        Assert.Equal(typeof(IndexMethod), type.GetProperty("Method")!.PropertyType);
        Assert.Equal(5, type.GetConstructors().Single().GetParameters().Length);
    }
}
