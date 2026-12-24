namespace Neemle.OrmLite.Nodes;

public enum ConstraintSource
{
    Constraint,
    Index,
}

public sealed record ExistingTablesQuery(Param Tables) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.CatalogGuard];

    public override IReadOnlyList<Node> Children() => [Tables];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record ConstraintColumnsOf(ConstraintSource Source, Param Target) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.CatalogGuard];

    public override IReadOnlyList<Node> Children() => [Target];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record SoftTrashBranch(
    string Entity,
    string Table,
    string KeyColumn,
    string? LabelColumn,
    string SoftColumn,
    string? ProjectColumn,
    Where Filter) : Node
{
    public override IReadOnlyList<Node> Children() => [Filter];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record SoftTrashUnion(NodeList Branches, Param Limit, Param Offset) : Node
{
    public override IReadOnlyList<Node> Children() => [.. Branches, Limit, Offset];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}
