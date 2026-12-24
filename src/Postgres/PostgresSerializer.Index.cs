using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Postgres;

public sealed partial class PostgresSerializer
{
    // An inverted index is written USING gin, and every term carries the operator class of the index. The collation
    // comes before the class, and an explicit ASC is never written (the engine refuses it for this access method);
    // DESC and NULLS FIRST/LAST are written when they were asked, so the engine refuses them in its own words
    // instead of the library dropping them. An ordered index is the base text.
    internal override void WriteIndexMethodAndTerms(CreateIndex node)
    {
        if (node.Method.OperatorClass is not { } operatorClass)
        {
            base.WriteIndexMethodAndTerms(node);
            return;
        }
        var name = operatorClass switch
        {
            InvertedOperatorClass.JsonPathContainment => PostgresDdlDataLiterals.JsonPathContainmentClass,
            InvertedOperatorClass.TrigramText => PostgresDdlDataLiterals.TrigramTextClass,
            _ => throw new NotSupportedException(
                $"PostgreSQL has no spelling for the inverted operator class {operatorClass} (CreateIndex.Method)."),
        };
        W.Atom(PostgresDdlDataLiterals.UsingKeyword).Atom(PostgresDdlDataLiterals.InvertedAccessMethod);
        W.Open();
        var first = true;
        foreach (var term in node.Terms)
        {
            if (!first) W.Comma();
            first = false;
            WriteInvertedTerm(term, name);
        }
        W.Close();
    }

    internal override void WriteConcurrencyOption(CreateIndex node)
    {
        if (node.Concurrently) W.Atom(PostgresDdlDataLiterals.ConcurrentlyKeyword);
    }

    private void WriteInvertedTerm(Node term, string operatorClass)
    {
        var order = term as OrderTerm;
        Write(order is null ? term : order.Operand);
        if (order?.Collation is { } collation) W.Ddl(DdlKw.Collate).Ident(collation);
        W.Atom(operatorClass);
        if (order is null) return;
        if (order.Descending) W.Kw(Kw.Desc);
        if (order.Nulls != NullsPlacement.Unspecified)
            W.Kw(Kw.Nulls).Kw(order.Nulls == NullsPlacement.First ? Kw.First : Kw.Last);
    }
}
