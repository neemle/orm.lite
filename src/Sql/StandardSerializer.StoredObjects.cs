using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sql;

public abstract partial class StandardSerializer
{
    public virtual void Visit(DropTrigger node)
    {
        W.Ddl(DdlKw.Drop).Ddl(DdlKw.Trigger);
        if (node.IfExists) WriteIfExists();
        W.Ident(node.Trigger).Ddl(DdlKw.On).Ident(node.Table);
    }

    public virtual void Visit(DropFunction node) =>
        throw new NotSupportedException($"{GetType().Name} has no spelling for a stored function.");
}
