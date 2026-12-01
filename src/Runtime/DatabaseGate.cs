#nullable enable
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Neemle.OrmLite;

/// <summary>
/// The in-process gate of one database: every leased connection holds a <see cref="GateTicket"/> from before it opens
/// until it is released, and one exclusive acquirer at a time can raise the gate so that no new ticket is granted and
/// wait for the tickets in force to drain. Gates are shared by the key <see cref="ISqlProvider.DatabaseKeyOf"/> gives, so
/// every <see cref="GatedDataSource"/> of one database meets in one gate; a null key is private to its data source. The
/// registry is never pruned (one small object per distinct database, as the SQLite writer gate does).
/// </summary>
internal sealed class DatabaseGate
{
    private static readonly ConcurrentDictionary<string, DatabaseGate> s_gates = new(StringComparer.Ordinal);

    private readonly object _lock = new();
    private readonly SemaphoreSlim _acquirers = new(1, 1);
    private int _active;
    private bool _raised;
    private TaskCompletionSource? _lowered;
    private TaskCompletionSource? _drained;

    internal static DatabaseGate For(string? key) =>
        key is null ? new DatabaseGate() : s_gates.GetOrAdd(key, static _ => new DatabaseGate());

    // A ticket, at once while the gate is down; while it is raised the caller waits here (holding no connection) until
    // the gate is lowered or its token is cancelled. A cancelled waiter owns no state, so there is nothing to undo.
    internal async ValueTask<GateTicket> EnterAsync(CancellationToken ct)
    {
        while (true)
        {
            Task wait;
            lock (_lock)
            {
                if (!_raised)
                {
                    _active++;
                    return new GateTicket(this);
                }
                wait = (_lowered ??= NewSignal()).Task;
            }
            await wait.WaitAsync(ct);
        }
    }

    internal void Exit()
    {
        TaskCompletionSource? drained = null;
        lock (_lock)
        {
            if (--_active == 0) drained = _drained;
        }
        drained?.TrySetResult();
    }

    // Step one of an acquisition: one acquirer at a time per database. Disposing the slot frees it, exactly once.
    internal async ValueTask<IDisposable> SerializeAsync(CancellationToken ct)
    {
        await _acquirers.WaitAsync(ct);
        return new Slot(_acquirers);
    }

    // Raises the gate (new entries wait) and waits for the tickets in force to be released. On any failure the gate is
    // lowered again and the same exception propagates; only the serialized acquirer ever raises, so a lower can never
    // clear another acquirer's raise.
    internal async Task RaiseAndDrainAsync(CancellationToken ct)
    {
        Task? drained = null;
        lock (_lock)
        {
            _raised = true;
            if (_active > 0) drained = (_drained = NewSignal()).Task;
        }
        try
        {
            if (drained is not null) await drained.WaitAsync(ct);
        }
        catch
        {
            Lower();
            throw;
        }
    }

    // Lets the waiting entries in. Idempotent.
    internal void Lower()
    {
        TaskCompletionSource? waiters;
        lock (_lock)
        {
            _raised = false;
            _drained = null;
            waiters = _lowered;
            _lowered = null;
        }
        waiters?.TrySetResult();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class Slot(SemaphoreSlim semaphore) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) semaphore.Release();
        }
    }
}

/// <summary>One leased connection's place in a <see cref="DatabaseGate"/>; releasing it twice counts once.</summary>
internal sealed class GateTicket(DatabaseGate gate)
{
    private DatabaseGate? _gate = gate;

    internal void Release() => Interlocked.Exchange(ref _gate, null)?.Exit();
}
