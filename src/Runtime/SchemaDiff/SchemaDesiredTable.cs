namespace Neemle.OrmLite;

// KeyGenerated (ORML-120): the sole key is a database-produced identity, so its column is created and observed as one;
// Namespace names where the table lives, which the name of a PostgreSQL identity sequence includes.
internal sealed record SchemaDesiredTable(
    string Name, IReadOnlyList<ColumnDescriptor> Columns, bool IsView, bool ComplexEffects, bool KeyGenerated = false,
    string Namespace = "");
