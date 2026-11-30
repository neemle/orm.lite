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
    /// Runs the BeforeDelete hooks of <typeparamref name="T"/> with a read-only copy of the key and returns the
    /// subscribers it ran; the generated DeleteAsync calls it before its statement, so a hook that throws leaves the row
    /// in place, and hands the result to <see cref="AfterDeleteAsync{T}(EntityDeleteHooks{T}, object[], int)"/>. A
    /// context from <c>ForReads()</c> refuses it first, as it refuses the delete itself, so no hook runs for a write
    /// that cannot happen.
    /// </summary>
    public static async ValueTask<EntityDeleteHooks<T>> BeforeDeleteAsync<T>(OrmContext db, object?[] key) where T : class
    {
        ArgumentNullException.ThrowIfNull(db);
        db.RequirePrimary("a write");
        var hooks = EntityDeleteHooks<T>.Of(Of<T>(db));
        await hooks.RunAsync(key, static (s, k) => s.BeforeDeleteAsync(k));
        return hooks;
    }

    /// <summary>
    /// Runs the AfterDelete hooks of the subscribers registered now, with a read-only copy of the key, once the delete
    /// returned <paramref name="rows"/>, and hands that count back.
    /// </summary>
    public static Task<int> AfterDeleteAsync<T>(OrmContext db, object?[] key, int rows) where T : class
    {
        ArgumentNullException.ThrowIfNull(db);
        return AfterDeleteAsync(EntityDeleteHooks<T>.Of(Of<T>(db)), key, rows);
    }

    /// <summary>
    /// Runs the AfterDelete hooks of exactly the subscribers whose BeforeDelete ran (ORML-127): a subscriber registered
    /// while the delete ran takes part from the next delete, as it does for insert and update.
    /// </summary>
    public static async Task<int> AfterDeleteAsync<T>(EntityDeleteHooks<T> hooks, object?[] key, int rows) where T : class
    {
        ArgumentNullException.ThrowIfNull(hooks);
        await hooks.RunAsync(key, static (s, k) => s.AfterDeleteAsync(k));
        return rows;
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

/// <summary>
/// ORML-127: the subscribers one delete of <typeparamref name="T"/> runs, taken once when its BeforeDelete hooks run, so
/// its AfterDelete hooks reach the same subscribers. Obtained from <see cref="OrmSubscribers.BeforeDeleteAsync{T}"/>.
/// </summary>
public sealed class EntityDeleteHooks<T> where T : class
{
    private static readonly EntityDeleteHooks<T> None = new([]);

    private readonly IEntitySubscriber<T>[] _subscribers;

    private EntityDeleteHooks(IEntitySubscriber<T>[] subscribers) => _subscribers = subscribers;

    // No subscribers is the shared instance, so a delete with no hooks allocates nothing for them.
    internal static EntityDeleteHooks<T> Of(IEntitySubscriber<T>[] subscribers) =>
        subscribers.Length == 0 ? None : new(subscribers);

    // Each hook gets the same read-only copy of the key, made only when there is a hook to give it to.
    internal async ValueTask RunAsync(object?[] key, Func<IEntitySubscriber<T>, IReadOnlyList<object?>, ValueTask> hook)
    {
        if (_subscribers.Length == 0) return;
        var copy = Array.AsReadOnly((object?[])key.Clone());
        foreach (var subscriber in _subscribers) await hook(subscriber, copy);
    }
}
