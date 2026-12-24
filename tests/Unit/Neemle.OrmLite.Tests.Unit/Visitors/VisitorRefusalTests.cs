using System.Reflection;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Visitors;

// ORML-389 and ORML-402 (Architecture Decision 465ce777, version 2): a visitor or a StandardSerializer subclass built
// for release 0.1.0 loads, and a node the release did not know is refused BY NAME at the first such node, never
// skipped. The visitor is EMITTED from the floor (not taken from the interface), every old body throws a sentinel,
// and each node is driven through node.Accept, the production path: a default body is visible through the interface
// type only.
public sealed class VisitorRefusalTests
{
    private const string Template =
        "{0} is not supported by {1}: it has no Visit({0}); " +
        "implement the member, or forward it to the visitor this one wraps.";

    private static readonly INodeVisitor Emitted = EmittedVisitor.Visitor();

    // Nodes with no child: a default that visits children cannot be told from a refusal on them (mutant M2,
    // equivalent).
    private static readonly string[] Leaves =
    [
        "CreateSequence", "DecimalLit", "DropConstraint", "DropFunction", "DropSequence",
        "DropTrigger", "NewUuid", "NextValue", "RenameTable", "SetComment",
    ];

    public static IEnumerable<object[]> Names() => RefusalTable.Rows.Keys.Select(name => new object[] { name });

    private static string Expected(string node, string visitor) => string.Format(Template, node, visitor);

    [Theory(DisplayName = "ORML-389 a node added since 0.1.0 is refused by name through Accept")]
    [MemberData(nameof(Names))]
    public void A_new_node_is_refused_by_name(string name)
    {
        var node = RefusalTable.Rows[name]();

        var failure = Assert.Throws<NotSupportedException>(() => node.Accept(Emitted));

        Assert.Equal(Expected(name, EmittedVisitor.VisitorName), failure.Message);
    }

    [Fact(DisplayName = "ORML-389 the emitted visitor has the 95 old members, and an old node reaches its body")]
    public void The_emitted_visitor_is_the_old_one()
    {
        var own = Emitted.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        Assert.Equal(95, own.Length);
        Assert.Equal(EmittedVisitor.VisitorName, Emitted.GetType().Name);
        var old = Assert.Throws<InvalidOperationException>(() => new Star().Accept(Emitted));
        Assert.Equal(EmittedVisitor.Sentinel, old.Message);
    }

    [Fact(DisplayName = "ORML-389 the rows with no child are the ten leaves, the other twelve carry one")]
    public void Twelve_rows_carry_a_child()
    {
        var leaves = RefusalTable.Rows.Where(row => row.Value().Children().Count == 0).Select(row => row.Key);

        Assert.Equal(Leaves, leaves.Order(StringComparer.Ordinal));
        Assert.Equal(12, RefusalTable.Rows.Count - Leaves.Length);
    }

    public static IEnumerable<object[]> LateSlots() =>
    [
        [
            "CheckDef",
            new ColumnDef("c", new StringLit("int")) { Check = new CheckDef("ck", new BoolLit(true)) },
        ],
        [
            "With",
            new Select([new Star()], With: new With([new CommonTable("c", new IntLit(1))])),
        ],
    ];

    [Theory(DisplayName = "ORML-389 a 0.1.0 walker of Children() refuses a later node in a slot added since, by name")]
    [MemberData(nameof(LateSlots))]
    public void A_walker_of_0_1_0_refuses_a_later_node_in_a_slot_added_since(string late, Node parent)
    {
        var walker = EmittedVisitor.Walker(typeof(ChildWalk).GetMethod(nameof(ChildWalk.Into))!);

        var failure = Assert.Throws<NotSupportedException>(() => parent.Accept(walker));

        Assert.Equal(Expected(late, EmittedVisitor.WalkerName), failure.Message);
    }

    [Theory(DisplayName = "ORML-389 a serializer built for 0.1.0 loads and refuses a custom-field node by name")]
    [InlineData("CustomFieldRead")]
    [InlineData("CustomFieldOperand")]
    public void A_serializer_of_0_1_0_refuses_a_custom_field_node(string name)
    {
        var serializer = EmittedVisitor.Serializer();
        var node = RefusalTable.Rows[name]();

        var failure = Assert.Throws<NotSupportedException>(() => node.Accept(serializer));

        Assert.Equal(Expected(name, EmittedVisitor.SerializerName), failure.Message);
        Assert.Equal(EmittedVisitor.SerializerName, serializer.GetType().Name);
    }

    [Theory(DisplayName = "ORML-389 a serializer built for 0.1.0 refuses three nodes in the base class's own words")]
    [InlineData("NewUuid", "V010Serializer has no spelling for a generated uuid.")]
    [InlineData("DropFunction", "V010Serializer has no spelling for a stored function.")]
    [InlineData(
        "SetComment",
        "SetComment reaches V010Serializer only after the provider has lowered it; compile it with DdlCompiler.")]
    public void A_serializer_of_0_1_0_refuses_three_nodes_in_its_own_words(string name, string message)
    {
        var serializer = EmittedVisitor.Serializer();
        var node = RefusalTable.Rows[name]();

        var failure = Assert.Throws<NotSupportedException>(() => node.Accept(serializer));

        Assert.Equal(message, failure.Message);
    }
}
