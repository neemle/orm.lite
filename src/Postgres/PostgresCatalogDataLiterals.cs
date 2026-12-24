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
}
