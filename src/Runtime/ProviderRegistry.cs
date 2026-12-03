using System.Collections.Concurrent;
using System.Data.Common;

namespace Neemle.OrmLite;

public interface IProviderFactory
{
    string Id { get; }

    ISqlProvider CreateProvider(OrmLiteOptions options);

    DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane);

    Task InitializeAsync(OrmLiteOptions options, DbDataSource source, CancellationToken ct) => Task.CompletedTask;

    // The read replica of OrmContext.ForReads(), or null when the options configure none. A provider that routes reads
    // to a replica overrides this; the default refuses a configured replica rather than ignoring it.
    DbDataSource? CreateReplicaDataSource(OrmLiteOptions options) =>
        string.IsNullOrWhiteSpace(options.ReplicaConnectionString) && options.ReplicaDataSource is null
            ? null
            : throw new InvalidOperationException(
                $"provider '{Id}' does not route reads to a replica; remove OrmLite:ReplicaConnectionString and OrmLiteOptions.ReplicaDataSource.");

    /// <summary>
    /// A data source whose connections end their session when they are closed (no pool keeps the session alive), used
    /// only for the connection of an exclusive maintenance scope; <c>OrmLite.OpenAsync</c> disposes it with the context.
    /// A provider whose scope holds session state that must not outlive the scope (a PostgreSQL session advisory lock)
    /// returns one. The default is null: the scope then uses the Ops lane's data source.
    /// </summary>
    DbDataSource? CreateExclusiveDataSource(OrmLiteOptions options) => null;

    /// <summary>
    /// How many connections of <paramref name="source"/>'s pool the library may hold at once before the next caller waits
    /// in the admission queue, when <c>OrmLite:Admission</c> sets no limit for the lane the source serves; null means no
    /// limit (the default, for a provider whose pool the library does not know). It is read once per lane when the
    /// context opens, and it MUST be a pure function of the source (the same source always gives the same answer, no
    /// state and no I/O): a pool is shared by every context handed the same source, and the first limit given for it is
    /// the one kept. A value below 1 is refused when the context opens.
    /// </summary>
    int? DefaultMaxActive(DbDataSource source) => null;

    /// <summary>
    /// Whether the limit of <see cref="DefaultMaxActive"/> is one for the whole database (a file that every lane and
    /// every context of this process shares, such as a SQLite file) rather than one per data source (a server's pool).
    /// The default is false.
    /// </summary>
    bool AdmissionPerDatabase => false;
}

public static class ProviderRegistry
{
    private static readonly ConcurrentDictionary<string, ISqlProvider> Providers =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, IProviderFactory> Factories = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> Installed =>
        Providers.Keys.Concat(Factories.Keys).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();

    public static void Register(ISqlProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        Providers[provider.Id] = provider;
    }

    public static void Register(IProviderFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        var seen = Factories.GetOrAdd(factory.Id, factory);
        if (!ReferenceEquals(seen, factory) && seen.GetType() != factory.GetType())
            throw new InvalidOperationException(
                $"provider '{factory.Id}' is already registered by {seen.GetType().FullName}; a second provider cannot take the same id.");
    }

    public static ISqlProvider? Find(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        id = id.Trim();
        if (Providers.TryGetValue(id, out var provider)) return provider;
        return Factories.TryGetValue(id, out var factory) ? factory.CreateProvider(new OrmLiteOptions()) : null;
    }

    public static ISqlProvider Require(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return Find(id) ?? throw new InvalidOperationException(
            $"provider '{id}' is not installed; add Neemle.OrmLite.{Capitalized(id.Trim())} "
            + "and register its provider.");
    }

    public static IProviderFactory Resolve(OrmLiteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var listing = Installed.Count == 0 ? "none" : string.Join(", ", Installed);
        if (string.IsNullOrWhiteSpace(options.Provider))
            throw new InvalidOperationException(
                "no provider is configured: set OrmLite:Provider to one of the installed providers. "
                + $"Installed providers: {listing}. There is no default provider.");
        if (Factories.TryGetValue(options.Provider.Trim(), out var factory)) return factory;
        if (Providers.ContainsKey(options.Provider.Trim()))
            throw new InvalidOperationException(
                $"provider '{options.Provider}' is registered as an ISqlProvider only, which has no factory to open "
                + "connections; register an IProviderFactory for it (referencing its package does this). "
                + $"Installed providers: {listing}.");
        throw new InvalidOperationException(
            $"provider '{options.Provider}' is not installed; add the package Neemle.OrmLite.{Capitalized(options.Provider.Trim())} "
            + $"to the application project (referencing the package registers the provider). Installed providers: {listing}.");
    }

    private static string Capitalized(string id) => char.ToUpperInvariant(id[0]) + id[1..].ToLowerInvariant();
}
