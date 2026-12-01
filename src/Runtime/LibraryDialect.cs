namespace Neemle.OrmLite;

// A dialect of the library's own providers (ORML-378). The set is closed: the constructor is private, so the two values
// below are all there are, and a provider carries one only by returning it from ISqlProvider.Dialect, which is internal.
// A Statement is stamped as runnable for a dialect, never for an Id a caller's provider can report, and runs only on a
// context or unit whose provider returns the same dialect.
internal sealed class LibraryDialect
{
    internal static readonly LibraryDialect Postgres = new("postgres");

    internal static readonly LibraryDialect Sqlite = new("sqlite");

    private LibraryDialect(string name) => Name = name;

    internal string Name { get; }
}
