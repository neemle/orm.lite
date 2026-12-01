#nullable enable
using System;
using System.Data.Common;

namespace Neemle.OrmLite;

/// <summary>The kind of constraint a statement broke.</summary>
public enum ConstraintViolationKind
{
    /// <summary>A unique index or constraint, or a primary key, already holds the value.</summary>
    Unique,

    /// <summary>A foreign key has no parent for the row written, or a row still references the parent changed or removed.</summary>
    ForeignKey,

    /// <summary>A check constraint refused the row.</summary>
    Check,

    /// <summary>A column that cannot be null got a null.</summary>
    NotNull,
}

/// <summary>
/// A statement the library ran broke a unique, foreign key, check or not-null constraint. It is the same exception on
/// every provider; the database driver's own exception is <see cref="Exception.InnerException"/>, unchanged. It
/// derives from <see cref="DbException"/> and forwards its <see cref="DbException.SqlState"/>, so code that catches
/// <see cref="DbException"/> keeps working. Its message names the kind and the identifiers and never a row value (the
/// driver's message, which can quote values, stays in the inner exception).
/// </summary>
public sealed class ConstraintViolationException : DbException
{
    public ConstraintViolationException(ConstraintViolationKind kind, DbException driverError,
        string? constraintName = null, string? table = null, string? column = null)
        : base(MessageOf(kind, constraintName, table, column), driverError ?? throw new ArgumentNullException(nameof(driverError)))
    {
        Kind = kind;
        ConstraintName = constraintName;
        Table = table;
        Column = column;
    }

    /// <summary>Which kind of constraint was broken.</summary>
    public ConstraintViolationKind Kind { get; }

    /// <summary>The name of the constraint, or null when the provider's driver does not report it.</summary>
    public string? ConstraintName { get; }

    /// <summary>The table the constraint belongs to, or null when the provider's driver does not report it.</summary>
    public string? Table { get; }

    /// <summary>The column, or null when the provider's driver does not report it.</summary>
    public string? Column { get; }

    /// <summary>The driver exception's SQLSTATE, where it has one.</summary>
    public override string? SqlState => (InnerException as DbException)?.SqlState;

    private static string MessageOf(ConstraintViolationKind kind, string? constraintName, string? table, string? column)
    {
        var text = "A " + kind switch
        {
            ConstraintViolationKind.Unique => "unique",
            ConstraintViolationKind.ForeignKey => "foreign key",
            ConstraintViolationKind.Check => "check",
            _ => "not-null",
        } + " constraint";
        if (constraintName is not null) text += " '" + constraintName + "'";
        if (table is not null) text += " on table '" + table + "'" + (column is null ? "" : ", column '" + column + "'");
        else if (column is not null) text += " on column '" + column + "'";
        return text + " was violated.";
    }
}
