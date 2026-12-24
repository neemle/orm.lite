namespace Neemle.OrmLite.Sqlite;

internal static class SqliteDataLiterals
{
    internal const string TimestampFormat = ParamLiterals.MomentFormat;

    internal const string ClockFormat = "%Y-%m-%dT%H:%M:%f";

    internal const string FractionTail = "0000Z";

    internal const string Now = "now";

    internal const string UnixEpoch = "unixepoch";

    internal const string SubSecond = "subsec";

    internal const string RebuildSuffix = "__orm_rebuild";

    // ORML-120: the copy of a rebuilt AUTOINCREMENT table takes the original's sqlite_sequence row; {0} is the copy and
    // {1} the original, each a SQL string literal.
    internal const string KeepSequence =
        "INSERT INTO \"sqlite_sequence\" (\"name\", \"seq\") SELECT {0}, \"seq\" FROM \"sqlite_sequence\" WHERE \"name\" = {1}";

    internal const string Quote = "'";

    internal const string DoubledQuote = "''";

    internal const string Autoincrement = "AUTOINCREMENT";

    internal const string WithoutKeyword = "WITHOUT";

    internal const string RowidKeyword = "ROWID";

    internal const string MarkerTable = "orm_object_markers";

    internal const string MarkerKeyColumn = "object_key";

    internal const string MarkerValueColumn = "marker";

    internal const string MarkerSeparator = ":";

    internal const string SequenceTable = "orm_sequences";

    internal const string SequenceNameColumn = "name";

    internal const string SequenceStartColumn = "start";

    internal const string SequenceIncrementColumn = "increment";

    internal const string SequenceLastColumn = "last";

    internal const string SequenceOwnerColumn = "created_by";

    internal const string ColumnKind = "column";

    internal const string ViewKeyword = "VIEW";

    internal const string TriggerKeyword = "TRIGGER";

    internal const string IndexKind = "index";

    internal const string ViewKind = "view";

    internal const string RefusedMarkerAttribution =
        "the marker key '{0}' of table '{1}' cannot be told from a marker of table '{2}' (a table name may hold a dot, so "
        + "'column:{3}' names a column of either); the rename is refused before any statement runs, with every marker "
        + "left as it was. Rename or drop the table '{2}' first, or rename the table with MigrationBuilder.Raw.";

    internal const string BoundPrimaryKey = "belongs to the primary key";

    internal const string BoundUnique = "belongs to a unique constraint";

    internal const string BoundForeignKey = "takes part in a foreign key";

    internal const string NoAction = "NO ACTION";

    internal const string SetNull = "SET NULL";

    internal const string ListSeparator = ", ";

    internal const string ExpressionTerm = "<expression>";

    internal const string SchemaTable = "sqlite_schema";

    internal const string MainSchema = "main";

    internal const string TableType = "table";

    internal const string IndexType = "index";

    internal const string TriggerType = "trigger";

    internal const string ViewType = "view";

    internal const string ExplicitIndexOrigin = "c";

    internal const string Collations = "BINARY, NOCASE, RTRIM";

    internal const string CollationSeparator = ", ";

    internal const string CollationMessage = "SQLite index term uses collation '{0}', which provider 'sqlite' does not have; its collations are {1}.";

    internal const string DecimalTermMessage =
        "Index '{0}' on '{1}': column '{2}' is a decimal, which provider 'sqlite' stores as text ordered and compared as a number (collation orm_decimal), so a collation or lower() on it would override that and is refused; index the column as it is.";

    internal const string DuplicateKeyMessage =
        "cannot recreate unique index {0} on {1} ({2}): a duplicate key exists, nothing was deleted";

    internal const string SoftRowsMessage =
        "cannot drop {0} from {1}: {2} soft-deleted row(s) would read as live";

    internal const string IndexOwner = "index";

    internal const string ConstraintOwner = "constraint";

    internal const string CollisionMessage =
        "Live-only index {0} on table {1} over columns ({2}) cannot take effect: {3} {4} is unique over the same columns without a live-row predicate. "
        + "Convert it with an explicit migration: create the partial index, then drop the total one.";
}
