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
    /// The kind of constraint an SQLSTATE reports: 23505 unique, 23503 foreign key, 23514 check, 23502 not-null. Every
    /// other state, the other 23xxx ones included (an exclusion constraint is 23P01), is null.
    /// </summary>
    public static ConstraintViolationKind? ConstraintKindOf(string? sqlState) => sqlState switch
    {
        "23505" => ConstraintViolationKind.Unique,
        "23503" => ConstraintViolationKind.ForeignKey,
        "23514" => ConstraintViolationKind.Check,
        "23502" => ConstraintViolationKind.NotNull,
        _ => null,
    };
}
