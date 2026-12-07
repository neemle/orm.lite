using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Visitors;

// The body a visitor of release 0.1.0 has when it walks the public Children() of a node (a parameter collector, a
// capability scan). Public, because the type emitted by EmittedVisitor.Walker calls it.
public static class ChildWalk
{
    public static void Into(INodeVisitor visitor, Node node)
    {
        foreach (var child in node.Children())
            child.Accept(visitor);
    }
}
