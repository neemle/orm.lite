namespace Neemle.OrmLite;

// Raised when a migration drops a trigger or a function the library itself installs for row history: dropping it would
// leave tracked tables unrecorded, so the migration is refused before any statement of it runs.
public sealed class LibraryOwnedObjectException : InvalidOperationException
{
    public LibraryOwnedObjectException(string provider, string kind, string name)
        : base($"the {kind} '{name}' belongs to row history on provider '{provider}', so a migration cannot drop it with DropTrigger or DropFunction; nothing was executed.")
    {
        Provider = provider;
        Kind = kind;
        Name = name;
    }

    public string Provider { get; }

    public string Kind { get; }

    public string Name { get; }
}
