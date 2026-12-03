namespace Neemle.OrmLite.Sqlite;

// ORML-291: the text a whole-row read wraps around a column when it splits the stored definition of that column, which names
// the column in a refusal of SqliteColumnText. Named constants only: the rule files write single-token literals.
internal static class SqliteTableReadDataLiterals
{
    internal const string Where = "column '{0}' of table '{1}'";
}
