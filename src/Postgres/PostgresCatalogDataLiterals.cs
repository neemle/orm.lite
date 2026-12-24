namespace Neemle.OrmLite.Postgres;

internal static class PostgresCatalogDataLiterals
{
    internal const string ConstraintHead =
        "SELECT a.attname FROM pg_constraint k CROSS JOIN LATERAL unnest(k.conkey) WITH ORDINALITY AS c(attnum, ord)"
        + " JOIN pg_attribute a ON a.attrelid = k.conrelid AND a.attnum = c.attnum WHERE k.conname =";

    internal const string ConstraintTail =
        "AND k.contype IN ('p', 'u', 'x') AND pg_table_is_visible(k.conrelid) ORDER BY c.ord";

    internal const string IndexHead =
        "SELECT a.attname FROM pg_class r JOIN pg_index i ON i.indexrelid = r.oid CROSS JOIN LATERAL unnest(i.indkey::int2[])"
        + " WITH ORDINALITY AS c(attnum, ord) JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = c.attnum"
        + " WHERE r.relname =";

    internal const string IndexTail =
        "AND r.relkind = 'i' AND pg_table_is_visible(r.oid) AND c.attnum > 0 AND c.ord <= i.indnkeyatts ORDER BY c.ord";

    internal const string TextArray = "text[]";

    internal const string SequenceDrawHead = "SELECT pg_catalog.nextval(c.oid) FROM pg_catalog.pg_class c";

    internal const string SequenceDrawSeries = "CROSS JOIN pg_catalog.generate_series(1,";

    internal const string SequenceDrawSeriesAlias = ") AS g(n)";

    internal const string SequenceDrawName = "WHERE c.oid = pg_catalog.to_regclass(pg_catalog.quote_ident(";

    internal const string SequenceDrawKind = ")) AND c.relkind = 'S'";

    internal const string SequenceDrawOrder = "ORDER BY g.n";
}
