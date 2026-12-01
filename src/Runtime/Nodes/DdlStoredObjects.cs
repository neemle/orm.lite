namespace Neemle.OrmLite.Nodes;

/// <summary>Drops the trigger <paramref name="Trigger"/> of <paramref name="Table"/>.</summary>
public sealed record DropTrigger(string Table, string Trigger, bool IfExists = true) : Leaf
{
    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

/// <summary>Drops the function <paramref name="Function"/> that takes no argument.</summary>
public sealed record DropFunction(string Function, bool IfExists = true) : Leaf
{
    public override IReadOnlyList<Capability> Requires() => [Capability.StoredFunction];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}
