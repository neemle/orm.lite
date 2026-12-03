namespace Neemle.OrmLite.Postgres;

// ORML-291: the native type spellings the catalogue's format_type gives, that a whole-row read maps. Named constants only: the
// rule files write single-token literals.
internal static class PostgresTableReadDataLiterals
{
    internal const string DoublePrecision = "double precision";

    internal const string CharacterVarying = "character varying";

    internal const string TimestampWithZone = "timestamp with time zone";

    internal const string TimestampWithoutZone = "timestamp without time zone";
}
