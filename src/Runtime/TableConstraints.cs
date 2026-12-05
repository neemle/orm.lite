using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public static class TableConstraints
{
    public static TableBuilder ForeignKey(
        this TableBuilder table, string name, string column, string refTable, string refColumn,
        ReferentialAction? onDelete = null, ReferentialAction? onUpdate = null)
    {
        ConstraintNames.Require(name, nameof(name), nameof(ForeignKey));
        return table.AddConstraint(new ForeignKeyDef(
            name, DdlLiterals.Columns([column]), refTable, DdlLiterals.Columns([refColumn]), onDelete, onUpdate));
    }

    /// <summary>
    /// Declares the named table-level constraint <c>CONSTRAINT name CHECK (predicate)</c>, written after the columns in the order the
    /// calls were made. A row for which the predicate is false is refused by the database (<see cref="ConstraintViolationException"/> of
    /// kind check); a row for which it is NULL passes, on both providers. The name is one namespace with the other constraints of the
    /// table (compared without regard to ASCII case). A null table, name or predicate, a blank name and a predicate that reads the
    /// clock (<see cref="ColumnValue.Now"/>) or generates a value (<see cref="ColumnValue.NewUuid"/>) are refused at the call; a column the predicate names that the table does not declare
    /// (names are compared exactly) and a name another constraint of the table carries are refused by name when
    /// <see cref="MigrationBuilder.CreateTable"/> returns.
    /// </summary>
    public static TableBuilder Check(this TableBuilder table, string name, ColumnPredicate predicate)
    {
        ArgumentNullException.ThrowIfNull(table);
        return table.AddConstraint(CheckRules.Definition(name, predicate, nameof(Check)));
    }

    /// <summary>
    /// Declares the named CHECK <c>CONSTRAINT name CHECK (predicate)</c> as a clause of the already declared column
    /// <paramref name="column"/> (written after the column's other clauses), as <see cref="Check"/> does at the table level; a column
    /// that is not declared yet and a column that already carries a column-level check are refused by name (a second check is a
    /// table-level <see cref="Check"/>). The predicate may name any column of the table.
    /// </summary>
    public static TableBuilder ColumnCheck(this TableBuilder table, string column, string name, ColumnPredicate predicate)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(column);
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("ColumnCheck: the column name is empty or blank.", nameof(column));
        if (TextDefects.Of(column) is { } defect)
            throw new ArgumentException($"ColumnCheck: the column name holds {defect}.", nameof(column));
        return table.AttachCheck(column, CheckRules.Definition(name, predicate, nameof(ColumnCheck)));
    }

    /// <summary>
    /// Declares the table-level PRIMARY KEY over <paramref name="columns"/>, in the order written (the key position of a column is
    /// its place in the list). The key is unnamed, as the key of an entity is: PostgreSQL names it <c>&lt;table&gt;_pkey</c> and
    /// SQLite keeps no name, so <see cref="ISchemaCatalog.ConstraintAsync"/> reads it by that name on PostgreSQL only; the columns
    /// carry it on both, as <see cref="CatalogColumn.KeyPosition"/>. A null, empty or repeated column list, a null or blank column
    /// is refused at the call; a column the table does not declare, a column declared nullable, a second call, and a column-level
    /// <c>primaryKey: true</c> beside it are refused by name when <see cref="MigrationBuilder.CreateTable"/> returns, in whatever
    /// order the calls were made. Declare the key columns with <c>nullable: false</c>.
    /// </summary>
    public static TableBuilder PrimaryKey(this TableBuilder table, params string[] columns)
    {
        ArgumentNullException.ThrowIfNull(table);
        return table.AddConstraint(new TablePrimaryKey(DdlLiterals.Columns(ConstraintNames.RequireColumns(columns, nameof(columns), "PrimaryKey"))));
    }

    /// <summary>
    /// Declares the named table-level constraint <c>CONSTRAINT name UNIQUE (columns)</c>, columns in the order written. A row
    /// that repeats the whole tuple is refused by the database; tuples that differ in one column, and tuples with a NULL in any
    /// column, repeat freely on both providers. The name is one namespace with the other constraints of the table (compared
    /// without regard to ASCII case) and, on PostgreSQL, also names the index that backs the constraint, so no other relation of
    /// the schema may carry it. A null or blank name, a null, empty or repeated column list, a null or blank column is refused
    /// at the call; a column the table does not declare and a name another constraint of the table carries are refused by name
    /// when <see cref="MigrationBuilder.CreateTable"/> returns.
    /// </summary>
    public static TableBuilder Unique(this TableBuilder table, string name, params string[] columns)
    {
        ArgumentNullException.ThrowIfNull(table);
        ConstraintNames.Require(name, nameof(name), "Unique");
        return table.AddConstraint(new UniqueDef(name, DdlLiterals.Columns(ConstraintNames.RequireColumns(columns, nameof(columns), "Unique"))));
    }
}
