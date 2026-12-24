using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sql;

public abstract partial class StandardSerializer
{
    public virtual void Visit(NextValue node) => throw INodeVisitor.Unsupported(this, node);
}
