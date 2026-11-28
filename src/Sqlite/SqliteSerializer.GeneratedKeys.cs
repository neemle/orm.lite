using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteSerializer
{
    // ORML-120: an INTEGER PRIMARY KEY is SQLite's rowid, which the engine fills in when an insert leaves it out.
    public override void Visit(GeneratedKeyColumn node)
    {
        W.Ident(node.Column);
        W.Atom("INTEGER");
        W.Ddl(DdlKw.Primary).Kw(Kw.Key);
    }
}
