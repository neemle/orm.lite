namespace Neemle.OrmLite;

// A foreign key of an existing table as the database holds it (ORML-359). Columns are the local columns in the key's
// column order. Name is null where the provider cannot attribute one to the key; an absent name is never compared.
public sealed record SchemaObservedForeignKey(
    string? Name, IReadOnlyList<string> Columns, SchemaObservedKeyTarget Target, SchemaObservedKeyActions Actions);
