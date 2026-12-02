namespace Neemle.OrmLite;

// Raised when a migration drops a trigger or a function the library itself installs for row history, or drops a constraint
// of a table the library keeps for itself (its migration history, its row history and, on SQLite, its object markers):
// either would break the library's own bookkeeping, so the migration is refused before any statement of it runs.
public sealed class LibraryOwnedObjectException : InvalidOperationException
{
    internal const string TableKind = "table";

    public LibraryOwnedObjectException(string provider, string kind, string name)
        : base($"the {kind} '{name}' belongs to row history on provider '{provider}', so a migration cannot drop it with DropTrigger or DropFunction; nothing was executed.")
    {
        Provider = provider;
        Kind = kind;
        Name = name;
    }

    // A constraint of a table the library keeps for itself: <paramref name="name"/> is the table, <paramref name="operation"/>
    // the migration operation that was refused.
    internal LibraryOwnedObjectException(string provider, string kind, string name, string operation)
        : base($"the {kind} '{name}' belongs to the library on provider '{provider}', so a migration cannot change its constraints with {operation}; nothing was executed.")
    {
        Provider = provider;
        Kind = kind;
        Name = name;
    }

    public string Provider { get; }

    public string Kind { get; }

    public string Name { get; }
}
