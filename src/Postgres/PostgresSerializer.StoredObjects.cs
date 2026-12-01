using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Postgres;

public sealed partial class PostgresSerializer
{
    // The empty parentheses name the zero-argument function, so an overload with arguments is untouched; no CASCADE.
    public override void Visit(DropFunction node)
    {
        W.Ddl(DdlKw.Drop).Ddl(DdlKw.Function);
        if (node.IfExists) WriteIfExists();
        W.Ident(node.Function).CallOpen().Close();
    }
}
