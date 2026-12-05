namespace Neemle.OrmLite;

// KeyGenerated (ORML-120): the sole key is a database-produced identity, so its column is created and observed as one;
// Namespace names where the table lives, which the name of a PostgreSQL identity sequence includes.
// ForeignKeys (ORML-118): the model declares a foreign key on the table, so such a table is never given a new column
// here (the new column may carry the key) and a table created with a key is refused through the constraints of its
// baseline.
// DeclaredKeys (ORML-359): those keys, which the comparison matches against the keys the database holds (the keys of a
// declared link live on a join table, which is not a model table). They are no part of any recipe or identity.
// KeyColumns (ORML-590): the names of the key columns in key order (EntityDescriptor.KeyColumns), so a composite key is compared
// by position and set; a column's 1-based place in it is KeyPosition, 0 for a column that is not part of the key.
internal sealed record SchemaDesiredTable(
    string Name, IReadOnlyList<ColumnDescriptor> Columns, IReadOnlyList<string> KeyColumns, bool IsView,
    bool ComplexEffects, bool KeyGenerated = false, string Namespace = "", bool ForeignKeys = false)
{
    internal IReadOnlyList<ForeignKeyDescriptor> DeclaredKeys { get; init; } = [];

    internal int KeyPosition(string column) => KeyColumns.ToList().IndexOf(column) + 1;
}
