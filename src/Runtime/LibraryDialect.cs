namespace Neemle.OrmLite;

// The dialect of one of the library's own providers (ORML-378). A provider mints its dialect once, in a static field, and
// returns it from ISqlProvider.Dialect, which is internal: only an assembly the Runtime grants InternalsVisibleTo (by its
// key) can mint or return one, so a provider written in a consumer's assembly has none. A Statement is stamped as runnable
// for a dialect, never for an Id a caller's provider can report, and runs only on a context or unit whose provider
// returns the same dialect (the same instance). The Runtime names no provider, so the name is the provider's own.
internal sealed class LibraryDialect
{
    private LibraryDialect(string name) => Name = name;

    internal string Name { get; }

    internal static LibraryDialect For(string name) => new(name);
}
