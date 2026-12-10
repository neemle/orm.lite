using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Postgres;

public sealed partial class PostgresSerializer
{
    public override void Visit(ExistingTablesQuery node)
    {
        W.Kw(Kw.Select).Bare("t").Kw(Kw.From).Func("unnest");
        Write(node.Tables);
        W.Attach("::").Atom(PostgresCatalogDataLiterals.TextArray).Close().Kw(Kw.As).Bare("t").Kw(Kw.Where)
            .Kw(Kw.Exists).Open().Kw(Kw.Select).Int(1).Kw(Kw.From).Bare("pg_class").Bare("c").Kw(Kw.Where)
            .Bare("c.oid").Atom("=").Func("to_regclass").Func("quote_ident").Bare("t").Close().Close()
            .Kw(Kw.And).Bare("c.relkind").Kw(Kw.In).Open().Str("p").Comma().Str("r").Close().Close();
    }

    public override void Visit(ConstraintColumnsOf node)
    {
        var constraint = node.Source == ConstraintSource.Constraint;
        W.Atom(constraint ? PostgresCatalogDataLiterals.ConstraintHead : PostgresCatalogDataLiterals.IndexHead);
        Write(node.Target);
        W.Atom(constraint ? PostgresCatalogDataLiterals.ConstraintTail : PostgresCatalogDataLiterals.IndexTail);
    }

    protected override void WriteTrashLabel(string column)
    {
        W.Func("left").Ident(column).Attach("::").Atom("text").Comma().Int(TrashLabelChars).Close();
    }

    protected override void WriteTypedNull(CastType type)
    {
        W.Kw(Kw.Null).Attach("::");
        WriteCastType(type);
    }
}
