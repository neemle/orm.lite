using System.Data.Common;
using Npgsql;

namespace Neemle.OrmLite.Postgres;

public sealed partial class PostgresProvider
{
    public ConstraintViolationException? ClassifyConstraintViolation(DbException error) =>
        error is PostgresException { SqlState: { } state } driver && ConstraintKindOf(state) is { } kind
            ? new ConstraintViolationException(kind, driver, driver.ConstraintName, driver.TableName, driver.ColumnName)
            : null;

    /// <summary>
    /// The kind of constraint an SQLSTATE reports: 23505 unique, 23503 and 23001 foreign key, 23514 check, 23502
    /// not-null. 23001 (restrict_violation) is what a parent delete or update blocked by an ON DELETE/UPDATE RESTRICT
    /// key reports, structurally the same as 23503 (constraint and referencing table). The kind is read from the
    /// SQLSTATE alone, so a user RAISE with ERRCODE restrict_violation is a ForeignKey too, with no constraint name or
    /// table. Every other state, the other 23xxx ones included (an exclusion constraint is 23P01), is null.
    /// </summary>
    public static ConstraintViolationKind? ConstraintKindOf(string? sqlState) => sqlState switch
    {
        "23505" => ConstraintViolationKind.Unique,
        "23503" or "23001" => ConstraintViolationKind.ForeignKey,
        "23514" => ConstraintViolationKind.Check,
        "23502" => ConstraintViolationKind.NotNull,
        _ => null,
    };
}
