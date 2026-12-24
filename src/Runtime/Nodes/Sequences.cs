namespace Neemle.OrmLite.Nodes;

public sealed record NextValue(string Sequence, int Count) : Leaf
{
    public override IReadOnlyList<Capability> Requires() => [Capability.Sequence];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}
