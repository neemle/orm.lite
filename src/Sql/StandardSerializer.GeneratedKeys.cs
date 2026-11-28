using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sql;

public abstract partial class StandardSerializer : IGeneratedKeyNodeVisitor
{
    // ORML-120: the SQL standard identity column (PostgreSQL spells it this way); a provider overrides its own spelling.
    public virtual void Visit(GeneratedKeyColumn node)
    {
        W.Ident(node.Column);
        Write(new TypeRef(node.Kind));
        W.Atom("GENERATED").Kw(Kw.By).Ddl(DdlKw.Default).Kw(Kw.As).Atom("IDENTITY");
        W.Ddl(DdlKw.Primary).Kw(Kw.Key);
    }
}
