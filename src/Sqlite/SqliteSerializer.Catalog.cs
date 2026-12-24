using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteSerializer
{
    public override void Visit(ExistingTablesQuery node) =>
        Write(new Select(
            [new ColumnRef("name")],
            new TableRef(SqliteDataLiterals.SchemaTable),
            new Where(
            [
                new Compare(CompareOp.Equal, new ColumnRef("type"), new StringLit(SqliteDataLiterals.TableType)),
                new AnyOf(new ColumnRef("name"), node.Tables),
            ])));

    public override void Visit(ConstraintColumnsOf node)
    {
        W.Kw(Kw.Select).Bare("x.name").Kw(Kw.From).Func("pragma_index_xinfo");
        Write(node.Target);
        W.Close().Kw(Kw.As).Bare("x").Kw(Kw.Where);
        if (node.Source == ConstraintSource.Constraint)
        {
            W.Int(0).Atom("=").Int(1);
            return;
        }
        W.Bare("x.key").Atom("=").Int(1).Kw(Kw.And).Bare("x.cid").Atom(">=").Int(0)
            .Kw(Kw.Order).Kw(Kw.By).Bare("x.seqno");
    }
}
