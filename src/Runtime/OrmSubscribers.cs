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

    /// <summary>Registers a subscriber for the generated insert, update and delete of <typeparamref name="T"/>.</summary>
    public static OrmContext Subscribe<T>(this OrmContext db, IEntitySubscriber<T> subscriber) where T : class
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(subscriber);
        var byType = Registry.GetValue(db, static _ => new Dictionary<Type, object>());
        lock (byType)
        {
            var current = byType.TryGetValue(typeof(T), out var list) ? (IEntitySubscriber<T>[])list : [];
            byType[typeof(T)] = (IEntitySubscriber<T>[])[.. current, subscriber];
        }
        return db;
    }

    // A snapshot: a registration made while a call runs applies from the next call.
    internal static IEntitySubscriber<T>[] Of<T>(OrmContext db) where T : class
    {
        if (!Registry.TryGetValue(db, out var byType)) return [];
        lock (byType)
            return byType.TryGetValue(typeof(T), out var list) ? (IEntitySubscriber<T>[])list : [];
    }

    internal static async Task RunAsync<T>(IEntitySubscriber<T>[] subscribers, Func<IEntitySubscriber<T>, ValueTask> hook)
        where T : class
    {
        foreach (var subscriber in subscribers) await hook(subscriber);
    }
}
