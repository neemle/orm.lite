using System.Data.Common;
using Microsoft.Data.Sqlite;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteProvider
{
    // SQLite's driver reports the extended result code and nothing else structurally: the constraint, table and column
    // appear only in the message text, which is not parsed, so those three fields stay null.
    public ConstraintViolationException? ClassifyConstraintViolation(DbException error) =>
        error is SqliteException driver && ConstraintKindOf(driver.SqliteExtendedErrorCode) is { } kind
            ? new ConstraintViolationException(kind, driver)
            : null;

    /// <summary>
    /// The kind of constraint an extended result code reports: 2067 (UNIQUE), 1555 (PRIMARYKEY) and 2579 (ROWID) unique,
    /// 787 foreign key, 275 check, 1299 not-null. Every other code, the plain 19 and the trigger, data type, function
    /// and virtual table ones included, is null. 1811 (trigger) is deliberately left unclassified even though a parent
    /// delete or update blocked by an ON DELETE/UPDATE RESTRICT key reports it: a trigger RAISE reports the same code
    /// and message shape, the driver gives no constraint name, and the message text is never parsed, so no structural
    /// signal separates the two causes (ORML-363; the caller receives the driver's SqliteException).
    /// </summary>
    public static ConstraintViolationKind? ConstraintKindOf(int extendedResultCode) => extendedResultCode switch
    {
        2067 or 1555 or 2579 => ConstraintViolationKind.Unique,
        787 => ConstraintViolationKind.ForeignKey,
        275 => ConstraintViolationKind.Check,
        1299 => ConstraintViolationKind.NotNull,
        _ => null,
    };
}
