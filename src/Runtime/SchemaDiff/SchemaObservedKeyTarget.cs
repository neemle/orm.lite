namespace Neemle.OrmLite;

// The table a foreign key references and the referenced columns, in the key's own column order. Namespace is null where
// the provider reports no namespace for the target (SQLite: the main database).
public sealed record SchemaObservedKeyTarget(string? Namespace, string Table, IReadOnlyList<string> Columns);
