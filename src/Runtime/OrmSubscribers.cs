#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace Neemle.OrmLite;

/// <summary>
/// ORML-127: the entity subscribers of a context. Registration is typed (no reflection, no scanning) and lasts as long as
/// the context; the hooks of one type run in registration order.
/// </summary>
public static class OrmSubscribers
{
    private static readonly ConditionalWeakTable<OrmContext, Dictionary<Type, object>> Registry = new();

    // The subscribers of one type: registration appends; a call reads one snapshot, rebuilt only after a registration.
    private sealed class Registered<T> where T : class
    {
        public readonly List<IEntitySubscriber<T>> All = [];

        public IEntitySubscriber<T>[]? Snapshot;
    }

    /// <summary>Registers a subscriber for the generated insert, update and delete of <typeparamref name="T"/>.</summary>
    public static OrmContext Subscribe<T>(this OrmContext db, IEntitySubscriber<T> subscriber) where T : class
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(subscriber);
        var byType = Registry.GetValue(db, static _ => new Dictionary<Type, object>());
        lock (byType)
        {
            if (!byType.TryGetValue(typeof(T), out var found)) byType[typeof(T)] = found = new Registered<T>();
            var registered = (Registered<T>)found;
            registered.All.Add(subscriber);
            registered.Snapshot = null;
        }
        return db;
    }

    /// <summary>
    /// Runs the BeforeDelete hooks of <typeparamref name="T"/> with a read-only copy of the key; the generated DeleteAsync
    /// calls it before its statement, so a hook that throws leaves the row in place.
    /// </summary>
    public static Task BeforeDeleteAsync<T>(OrmContext db, object?[] key) where T : class =>
        DeleteHooksAsync<T>(db, key, static (s, k) => s.BeforeDeleteAsync(k));

    /// <summary>
    /// Runs the AfterDelete hooks of <typeparamref name="T"/> with a read-only copy of the key once the delete returned
    /// <paramref name="rows"/>, and hands that count back.
    /// </summary>
    public static async Task<int> AfterDeleteAsync<T>(OrmContext db, object?[] key, int rows) where T : class
    {
        await DeleteHooksAsync<T>(db, key, static (s, k) => s.AfterDeleteAsync(k));
        return rows;
    }

    private static async Task DeleteHooksAsync<T>(OrmContext db, object?[] key,
        Func<IEntitySubscriber<T>, IReadOnlyList<object?>, ValueTask> hook) where T : class
    {
        ArgumentNullException.ThrowIfNull(db);
        var copy = Array.AsReadOnly((object?[])key.Clone());
        foreach (var subscriber in Of<T>(db)) await hook(subscriber, copy);
    }

    // A snapshot: a registration made while a call runs applies from the next call.
    internal static IEntitySubscriber<T>[] Of<T>(OrmContext db) where T : class
    {
        if (!Registry.TryGetValue(db, out var byType)) return [];
        lock (byType)
        {
            if (!byType.TryGetValue(typeof(T), out var found)) return [];
            var registered = (Registered<T>)found;
            return registered.Snapshot ??= registered.All.ToArray();
        }
    }

    internal static async Task RunAsync<T>(IEntitySubscriber<T>[] subscribers, Func<IEntitySubscriber<T>, ValueTask> hook)
        where T : class
    {
        foreach (var subscriber in subscribers) await hook(subscriber);
    }
}
