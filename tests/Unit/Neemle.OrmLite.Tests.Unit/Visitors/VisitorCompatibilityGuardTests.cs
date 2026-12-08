using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.Visitors;

// ORML-389 and ORML-402, Architecture Decision 465ce777 (version 2): the forward guard of owner decision V.
// INodeVisitor keeps the 102 members of release 0.1.0 abstract and gives every member added later a refusing
// default body, so a visitor compiled against the release loads. The floor (VisitorCompatibilityFloor, read from
// the tag) does NOT roll at a release tag: the abstract set of every release is the same, and a later member extends
// RefusalTable, never the floor. Only an owner-approved BREAKING item that raises the floor edits it, and that item
// supersedes the decision.
public sealed class VisitorCompatibilityGuardTests
{
    private static readonly HashSet<string> Floor = [.. VisitorCompatibilityFloor.NodeVisitorMembers];

    private static readonly HashSet<string> SerializerFloor = [.. VisitorCompatibilityFloor.SerializerAbstractMembers];

    private static IEnumerable<MethodInfo> VisitorMethods() =>
        typeof(INodeVisitor).GetMethods().Concat(typeof(INodeVisitor).GetInterfaces().SelectMany(i => i.GetMethods()));

    private static string Key(MethodInfo method)
    {
        var parameters = method.GetParameters();
        return method.Name == "Visit" && parameters.Length == 1 ? parameters[0].ParameterType.Name : method.Name;
    }

    private static List<string> VisitNames() =>
        VisitorMethods().Where(m => m.Name == "Visit").Select(Key).ToList();

    [Fact(DisplayName = "ORML-389 G1 the abstract members of INodeVisitor are among the 102 of release 0.1.0")]
    public void G1_abstract_members_are_a_subset_of_the_floor()
    {
        var abstractNames = VisitorMethods().Where(m => m.IsAbstract).Select(Key).ToList();

        Assert.Empty(abstractNames.Except(Floor).ToList());
    }

    [Fact(DisplayName = "ORML-389 G1b the 102 members of release 0.1.0 are all still abstract, and are the only ones")]
    public void G1b_every_floor_member_is_still_abstract()
    {
        var abstractNames = VisitorMethods().Where(m => m.IsAbstract).Select(Key).ToList();

        Assert.Equal(abstractNames.Count, abstractNames.Distinct().Count());
        // A floor member that gained a default body would let a new visitor compile without it and the node would
        // silently be dropped: G1 alone (abstract is a subset of the floor) cannot see that.
        Assert.Empty(Floor.Except(abstractNames).ToList());
        Assert.Equal(102, abstractNames.Count);
    }

    [Fact(DisplayName = "ORML-389 G2 every member of the floor is still a void Visit of one node")]
    public void G2_every_floor_member_still_exists()
    {
        var nodes = typeof(Node).Assembly;
        var visits = VisitorMethods().Where(m => m.Name == "Visit").ToList();

        Assert.Equal(102, VisitorCompatibilityFloor.NodeVisitorMembers.Count);
        foreach (var name in VisitorCompatibilityFloor.NodeVisitorMembers)
        {
            var node = nodes.GetType("Neemle.OrmLite.Nodes." + name);
            Assert.True(node is not null, $"the floor names {name}, which is no node of Neemle.OrmLite.Nodes");
            var method = Assert.Single(visits, m => m.GetParameters().Single().ParameterType == node);
            Assert.Equal(typeof(void), method.ReturnType);
        }
    }

    [Fact(DisplayName = "ORML-389 G3 every member outside the floor is a virtual, non-final, non-static default")]
    public void G3_members_outside_the_floor_are_defaults()
    {
        var outside = VisitorMethods().Where(m => !Floor.Contains(Key(m))).ToList();

        Assert.NotEmpty(outside);
        foreach (var method in outside)
        {
            Assert.True(method.IsVirtual, $"{method.Name}({Key(method)}) is not virtual");
            Assert.False(method.IsFinal, $"{method.Name}({Key(method)}) is sealed");
            Assert.False(method.IsStatic, $"{method.Name}({Key(method)}) is static");
            Assert.False(method.IsAbstract, $"{method.Name}({Key(method)}) is abstract");
        }
    }

    [Fact(DisplayName = "ORML-389 G4 the Visit members are the floor and the refusal table, which are disjoint")]
    public void G4_every_member_is_in_the_floor_or_the_refusal_table()
    {
        var table = RefusalTable.Rows.Keys.ToList();
        var current = VisitNames();

        Assert.Empty(table.Intersect(Floor));
        Assert.Equal(current.Count, current.Distinct().Count());
        Assert.Equal([.. Floor.Union(table).Order(StringComparer.Ordinal)], [.. current.Order(StringComparer.Ordinal)]);
    }

    [Fact(DisplayName = "ORML-389 G5 the abstract members of StandardSerializer are among the 22 of release 0.1.0")]
    public void G5_serializer_abstract_members_are_a_subset_of_its_floor()
    {
        const BindingFlags Every =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        var abstractNames = typeof(StandardSerializer).GetMethods(Every).Where(m => m.IsAbstract).Select(Key).ToList();

        Assert.Equal(22, VisitorCompatibilityFloor.SerializerAbstractMembers.Count);
        Assert.Empty(abstractNames.Except(SerializerFloor).ToList());
    }

    [Fact(DisplayName = "ORML-389 G5b the 22 abstract serializer members of 0.1.0 still exist and are abstract")]
    public void G5b_serializer_floor_members_exist_and_stay_abstract()
    {
        const BindingFlags Every =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        var methods = typeof(StandardSerializer).GetMethods(Every);
        var existing = methods.Select(Key).ToHashSet();
        var abstractNames = methods.Where(m => m.IsAbstract).Select(Key).ToList();

        foreach (var name in VisitorCompatibilityFloor.SerializerAbstractMembers)
            Assert.True(existing.Contains(name), $"the serializer floor names Visit({name}), which no longer exists");
        Assert.Equal(abstractNames.Count, abstractNames.Distinct().Count());
        // A base member that became virtual lets a subclass built against 0.1.0 omit an override that a new
        // serializer would have been forced to write; G5 (abstract is a subset of the floor) cannot see that.
        Assert.Empty(SerializerFloor.Except(abstractNames).ToList());
        Assert.Equal(22, abstractNames.Count);
    }

    [Fact(DisplayName = "ORML-389 G5c each of the 21 later members of StandardSerializer is an overridable body")]
    public void G5c_serializer_has_an_overridable_body_for_each_added_node()
    {
        const BindingFlags Every =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        var visits = typeof(StandardSerializer).GetMethods(Every).Where(m => m.Name == "Visit").ToList();

        foreach (var name in RefusalTable.Rows.Keys)
        {
            // The documented guarantee: a serializer written against 0.1.0 needs no override of a later node. A
            // provider overrides only some of them, so the compiler pins these members for no one else.
            var method = Assert.Single(visits, m => Key(m) == name);
            Assert.True(method.IsPublic, $"StandardSerializer.Visit({name}) is not public");
            Assert.True(method.IsVirtual, $"StandardSerializer.Visit({name}) is not virtual");
            Assert.False(method.IsFinal, $"StandardSerializer.Visit({name}) is sealed");
            Assert.False(method.IsAbstract, $"StandardSerializer.Visit({name}) is abstract");
            Assert.False(method.IsStatic, $"StandardSerializer.Visit({name}) is static");
        }
    }

    [Fact(DisplayName = "ORML-389 the refusal table names 21 nodes, each factory builds the node of its key")]
    public void The_table_names_21_nodes()
    {
        Assert.Equal(21, RefusalTable.Rows.Count);
        foreach (var (name, factory) in RefusalTable.Rows)
            Assert.Equal(name, factory().Name);
    }
}
