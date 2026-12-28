#nullable enable
using System;
using System.Data.Common;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Neemle.OrmLite;

/// <summary>
/// The in-process gate of one database: every leased connection holds a <see cref="GateTicket"/> from before it opens
/// until it is released, and one exclusive acquirer at a time can raise the gate so that no new ticket is granted and
/// wait for the tickets in force to drain. A flow that holds the SQLite writer gate (see <see cref="WriterPass"/>) is
/// the one exception while the drain is on: it is let through a raised gate until the grant, because it holds what a
/// ticket holder may be waiting for. Gates are shared by the key <see cref="ISqlProvider.DatabaseKeyOf"/> gives, so
/// every <see cref="GatedDataSource"/> of one database meets in one gate; a null key is private to its data source. The
/// registry holds its gates weakly (<see cref="GateRegistry{T}"/>): a gate lives while a data source, a ticket, a scope
/// or a waiter can reach it, and is reclaimed when none can. A reclaimed gate leaves a small entry that a sweep removes
/// when the entries reach twice those that stayed after the previous sweep (at least 256), so after a peak of P
/// databases about P entries can stay until about P more distinct databases open: the entries held are bounded by
/// about twice the largest number of databases in use at once since the last sweep, not by the databases ever opened,
/// and the memory of a reclaimed gate is released when the garbage collector runs (the values are weak references).
/// </summary>
internal sealed class DatabaseGate
{
    private static readonly GateRegistry<DatabaseGate> s_gates = new();

    private readonly object _lock = new();
    private readonly SemaphoreSlim _acquirers = new(1, 1);
    private int _active;
    private bool _raised;
    // True exactly from the instant the last ticket of the drain is released (or at the raise when none was in force)
    // until Lower; decided in the same critical section as the count, so no entry can slip between the zero count and
    // the grant.
    private bool _granted;
    private TaskCompletionSource? _lowered;
    private TaskCompletionSource? _drained;

    // The admission state that belongs to the database or to a pool of it. It lives on the gate, so the gate registry is
    // the only per-database registry there is (whatever evicts or re-keys a gate does so for admission too). A database
    // that is one resource (a SQLite file) has ONE admission queue, shared by every lane and context; a data source that
    // is a pool (a server connection pool) has one per source INSTANCE, so lanes and contexts handed the same source share
    // its limit and an entry dies with the source. The first creator's limit is kept: the provider's default is a pure
    // function of what it is asked about. A gate that is ever pruned or re-keyed must first show that no admission state
    // is live on it: a second gate for the same database would start a second queue and count, and the limit would double.
    private Admission? _shared;
    private readonly ConditionalWeakTable<DbDataSource, Admission> _perSource = new();

    internal Admission SharedAdmission(int limit) =>
        Volatile.Read(ref _shared) ?? Interlocked.CompareExchange(ref _shared, new Admission(limit), null) ?? _shared!;

    internal Admission AdmissionOf(DbDataSource source, int limit) =>
        _perSource.GetValue(source, _ => new Admission(limit));

    internal static DatabaseGate For(string? key) =>
        key is null ? new DatabaseGate() : s_gates.GetOrCreate(key, static () => new DatabaseGate());

    // The entries of the registry (the shells of reclaimed gates included) and a sweep of those shells: for the tests.
    internal static int RegistryCount => s_gates.Count;

    internal static int SweepRegistry() => s_gates.Sweep();

    // A ticket, at once while the gate is down; while it is raised the caller waits here (holding no connection) until
    // the gate is lowered or its token is cancelled. A cancelled waiter owns no state, so there is nothing to undo.
    // A flow with an active writer pass for this gate is admitted at a raised gate until the grant (it holds the writer
    // gate, and nothing may wait at this gate while holding it); the pass is read once, on the entering flow.
    internal async ValueTask<GateTicket> EnterAsync(CancellationToken ct)
    {
        var passes = WriterPass.Holds(this);
        while (true)
        {
            Task wait;
            lock (_lock)
            {
                if (!_raised || (passes && !_granted))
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
            if (--_active == 0)
            {
                drained = _drained;
                if (_raised) _granted = true;
            }
        }
        drained?.TrySetResult();
    }

    // For a writer that holds no connection yet and is about to queue for the writer gate: it waits here, taking no
    // ticket, while the gate is raised, so a write that starts after an acquisition began waits for the scope exactly
    // like a read does. One that checked before the raise and takes the writer gate after it is an operation begun
    // before the acquisition and is let through by its pass.
    internal async ValueTask WaitLoweredAsync(CancellationToken ct)
    {
        while (true)
        {
            Task wait;
            lock (_lock)
            {
                if (!_raised) return;
                wait = (_lowered ??= NewSignal()).Task;
            }
            await wait.WaitAsync(ct);
        }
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
            else _granted = true;
        }
        try
        {
            // A token cancelled before an empty drain must not yield a scope.
            ct.ThrowIfCancellationRequested();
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
            _granted = false;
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

/// <summary>
/// One leased connection's place in a <see cref="DatabaseGate"/>; releasing it twice counts once. The connection's
/// admission slot, when it has one, rides the ticket: it is attached before the connection opens and is returned by the
/// same release, so no path that frees the ticket can leave the slot behind.
/// </summary>
internal sealed class GateTicket(DatabaseGate gate)
{
    private DatabaseGate? _gate = gate;
    private AdmissionSlot? _slot;

    // Set once, by the flow that took the ticket, before the connection opens: a second slot would be one nobody returns.
    internal void Attach(AdmissionSlot slot)
    {
        Debug.Assert(Volatile.Read(ref _slot) is null, "a gate ticket carries one admission slot");
        Volatile.Write(ref _slot, slot);
    }

    internal void Release()
    {
        Interlocked.Exchange(ref _slot, null)?.Release();
        ExitGate();
    }

    internal void ExitGate() => Interlocked.Exchange(ref _gate, null)?.Exit();
}
