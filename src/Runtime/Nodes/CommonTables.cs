namespace Neemle.OrmLite.Nodes;

// WITH [RECURSIVE] name AS (query), ...: the named reads a Select reads from by name. It stands in front of the
// Select that owns it, so a definition is in scope for that Select and its subqueries only.
public sealed record With(NodeList Tables, bool Recursive = false) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.CommonTableExpression];

    public override IReadOnlyList<Node> Children() => [.. Tables];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

// One definition. Its query was built by another Query, which numbered its parameters from its own first slot; the
// reader reserved slots for them and ParameterOffset moves every parameter of the definition onto those slots, so
// the two never share a parameter name.
public sealed record CommonTable(string Table, Node Query, int ParameterOffset = 0) : Node
{
    public bool Unscoped { get; init; }

    public override IReadOnlyList<Node> Children() => [Query];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

// left UNION ALL right: the seed and the step of a recursive definition.
public sealed record UnionAll(Node Left, Node Right) : Node
{
    public override IReadOnlyList<Node> Children() => [Left, Right];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}
