#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace Neemle.OrmLite;

/// <summary>
/// The registry of the in-process synchronization objects that are shared by database identity (the gate of one
/// database, the writer gate of one SQLite file). It holds each object WEAKLY: an object lives exactly as long as
/// something can reach it (a data source, a ticket, a writer pass, a scope, a waiter), and when nothing can, the
/// collector reclaims it and a later lookup makes a fresh one. There is no timer, no reference count and no evict call,
/// so an object that is still referenced can never be replaced: one key never has two live objects. What a reclaimed
/// object leaves is a small shell (the key and a dead reference); an amortized sweep removes the shells, so the entries
/// held follow the live databases, not the databases ever opened (ORML-413, ORML-445).
/// </summary>
internal sealed class GateRegistry<T> where T : class
{
    private readonly ConcurrentDictionary<string, WeakReference<T>> _entries = new(StringComparer.Ordinal);
    private readonly int _minimum;
    // The entries of the map as counted by the adds and the removals (the map's own Count takes every lock), the size
    // at which the next automatic sweep runs, and the single-flight flag of that sweep.
    private int _size;
    private int _threshold;
    private int _sweeping;

    // minimum: the size below which no automatic sweep runs; the threshold after a sweep is twice the entries that
    // stay.
    internal GateRegistry(int minimum = 256)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimum, 1);
        _minimum = minimum;
        _threshold = minimum;
    }

    // The entries held, the shells of reclaimed objects included.
    internal int Count => _entries.Count;

    // The object of the key while anything can reach it; otherwise a new one (the loser of a race drops its fresh
    // object, which has no side effect at construction, and takes the winner's). A dead entry is replaced only against
    // the exact dead reference, so a replacement made by another thread is never overwritten. Callers pass a static
    // lambda.
    internal T GetOrCreate(string key, Func<T> create)
    {
        while (true)
        {
            if (_entries.TryGetValue(key, out var weak))
            {
                if (weak.TryGetTarget(out var live)) return live;
                var replacement = create();
                if (_entries.TryUpdate(key, new WeakReference<T>(replacement), weak)) return replacement;
                continue;
            }
            var fresh = create();
            if (!_entries.TryAdd(key, new WeakReference<T>(fresh))) continue;
            Added();
            return fresh;
        }
    }

    // Removes the shells of reclaimed objects and returns how many. It removes only the exact (key, dead reference)
    // pair, which the dictionary applies atomically and by reference: an entry a racing GetOrCreate has just replaced
    // stays.
    internal int Sweep()
    {
        var removed = 0;
        var pairs = (ICollection<KeyValuePair<string, WeakReference<T>>>)_entries;
        foreach (var pair in _entries)
            if (!pair.Value.TryGetTarget(out _) && pairs.Remove(pair)) removed++;
        Interlocked.Add(ref _size, -removed);
        return removed;
    }

    // One caller at a time sweeps when the entries reach the threshold, and sets the next threshold from what stays.
    private void Added()
    {
        if (Interlocked.Increment(ref _size) < Volatile.Read(ref _threshold)) return;
        if (Interlocked.CompareExchange(ref _sweeping, 1, 0) != 0) return;
        try
        {
            Sweep();
            Volatile.Write(ref _threshold, Math.Max(_minimum, 2 * Volatile.Read(ref _size)));
        }
        finally
        {
            Volatile.Write(ref _sweeping, 0);
        }
    }
}
