using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public static class TableConstraints
{
    public static TableBuilder ForeignKey(
        this TableBuilder table, string name, string column, string refTable, string refColumn,
        ReferentialAction? onDelete = null, ReferentialAction? onUpdate = null) =>
        table.AddConstraint(new ForeignKeyDef(
            name, DdlLiterals.Columns([column]), refTable, DdlLiterals.Columns([refColumn]), onDelete, onUpdate));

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
