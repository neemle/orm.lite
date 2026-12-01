namespace Neemle.OrmLite;

// KeyGenerated (ORML-120): the sole key is a database-produced identity, so its column is created and observed as one;
// Namespace names where the table lives, which the name of a PostgreSQL identity sequence includes.
// ForeignKeys (ORML-118): the model declares a foreign key on the table. Foreign keys are not compared, so such a table
// is never given a new column here (the new column may carry the key; a table created with a key is refused through the
// constraints of its baseline), but one that already matches is NoOp.
internal sealed record SchemaDesiredTable(
    string Name, IReadOnlyList<ColumnDescriptor> Columns, bool IsView, bool ComplexEffects, bool KeyGenerated = false,
    string Namespace = "", bool ForeignKeys = false);
