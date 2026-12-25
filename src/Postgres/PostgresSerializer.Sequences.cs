using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Postgres;

public sealed partial class PostgresSerializer
{
    public override void Visit(NextValue node)
    {
        NameRules.Name(PostgresProvider.Instance, "sequence", nameof(NextValue) + ".sequence", node.Sequence);
        var batch = node.Count > 1;
        W.Atom(PostgresCatalogDataLiterals.SequenceDrawHead);
        if (batch)
        {
            W.Atom(PostgresCatalogDataLiterals.SequenceDrawSeries);
            Write(new Param(0, node.Count));
            W.Atom(PostgresCatalogDataLiterals.SequenceDrawSeriesAlias);
        }
        W.Atom(PostgresCatalogDataLiterals.SequenceDrawName);
        Write(new Param(batch ? 1 : 0, node.Sequence));
        W.Atom(PostgresCatalogDataLiterals.SequenceDrawKind);
        if (batch) W.Atom(PostgresCatalogDataLiterals.SequenceDrawOrder);
    }
}
