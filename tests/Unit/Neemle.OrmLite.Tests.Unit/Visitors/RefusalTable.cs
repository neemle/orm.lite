using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Visitors;

// The refusal table of ORML-389 and ORML-402 (Architecture Decision 465ce777): one factory for each member
// INodeVisitor gained after v0.1.0, keyed by a string literal of the node's name (never read by reflection, so the
// completeness guard compares two independent lists). A member added later is a new key here and a new refusing
// default in the interface; the floor (VisitorCompatibilityFloor) does not change. Every node with a child is built
// with at least one, so a default that visits its children is seen: the children are old nodes, whose emitted bodies
// throw the sentinel.
internal static class RefusalTable
{
    internal static readonly IReadOnlyDictionary<string, Func<Node>> Rows = Build();

    private static IReadOnlyDictionary<string, Func<Node>> Build()
    {
        var rows = new Dictionary<string, Func<Node>>(StringComparer.Ordinal);
        Expressions(rows);
        Queries(rows);
        Constraints(rows);
        Stored(rows);
        Data(rows);
        Schema(rows);
        return rows;
    }

    private static void Expressions(Dictionary<string, Func<Node>> rows)
    {
        rows["NewUuid"] = () => new NewUuid();
        rows["DecimalLit"] = () => new DecimalLit(1.5m);
        rows["CustomFieldRead"] = () => new CustomFieldRead(new ColumnRef("doc"), "field", CustomFieldKind.Text);
        rows["CustomFieldOperand"] = () => new CustomFieldOperand(new StringLit("1"), CustomFieldKind.Number);
    }

    private static void Queries(Dictionary<string, Func<Node>> rows)
    {
        rows["CommonTable"] = () => new CommonTable("c", new IntLit(1));
        rows["With"] = () => new With([new CommonTable("c", new IntLit(1))]);
        rows["UnionAll"] = () => new UnionAll(new IntLit(1), new IntLit(2));
    }

    private static void Constraints(Dictionary<string, Func<Node>> rows)
    {
        rows["UniqueDef"] = () => new UniqueDef("u", [new ColumnRef("a")]);
        rows["CheckDef"] = () => new CheckDef("ck", new BoolLit(true));
        rows["AddConstraint"] = () => new AddConstraint("t", new CheckDef("ck", new BoolLit(true)));
        rows["DropConstraint"] = () => new DropConstraint("t", "ck");
    }

    private static void Stored(Dictionary<string, Func<Node>> rows)
    {
        rows["DropTrigger"] = () => new DropTrigger("t", "tr");
        rows["DropFunction"] = () => new DropFunction("f");
        rows["SetComment"] = () => new SetComment("t", null, "text");
    }

    private static void Data(Dictionary<string, Func<Node>> rows)
    {
        rows["InsertSelect"] = () =>
            new InsertSelect("t", [new ColumnRef("a")], new Select([new ColumnRef("a")], new TableRef("s", "s")));
        rows["UpdateData"] = () =>
            new UpdateData("t", [new Assignment(new ColumnRef("a"), new IntLit(1))], new BoolLit(true));
        rows["DeleteDataWhere"] = () => new DeleteDataWhere("t", new BoolLit(true));
    }

    private static void Schema(Dictionary<string, Func<Node>> rows)
    {
        rows["RenameTable"] = () => new RenameTable("a", "b");
        rows["CreateSequence"] = () => new CreateSequence("s");
        rows["DropSequence"] = () => new DropSequence("s");
        rows["AlterColumn"] = () => new AlterColumn("t", "c", Default: new IntLit(1));
    }
}
