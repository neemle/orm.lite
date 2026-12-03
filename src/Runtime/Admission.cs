#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Neemle.OrmLite;

/// <summary>
/// The admission queue of one pool: at most <c>limit</c> slots are out at once and every further caller waits, in
/// arrival order, for a slot to be handed to it. It never rejects and has no length bound, no timeout and no priority;
/// the caller's cancellation is the only way out of the queue. All state is under one lock; a returned slot is handed
/// straight to the head of the queue (never back through a counter another caller could take); a waiter that is
/// granted a slot and cancelled at the same instant keeps the slot (the grant wins), so a slot is never lost to a race.
/// A flow that bypasses the queue is counted as active but never waits, so the active count can exceed the limit by
/// the bypassers, and nobody else is handed a slot while it does.
/// </summary>
internal sealed class Admission(int limit)
{
    private readonly object _lock = new();
    private readonly LinkedList<Waiter> _waiters = [];
    private int _active;

    // A pre-cancelled token throws before anything else, so it is never queued. A bypassing flow takes a slot at once
    // whatever the count; any other caller takes one at once only when nobody is waiting and the limit has room, and
    // otherwise joins the queue.
    internal ValueTask<AdmissionSlot> EnterAsync(bool bypass, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Waiter waiter;
        lock (_lock)
        {
            if (bypass || (_waiters.Count == 0 && _active < limit))
            {
                _active++;
                return new ValueTask<AdmissionSlot>(new AdmissionSlot(this));
            }
            waiter = new Waiter(this, ct);
            waiter.Node = _waiters.AddLast(waiter);
        }
        return WaitAsync(waiter, ct);
    }

    // How a queued waiter's token is watched. UnsafeRegister: the callback needs none of the caller's execution context.
    // Replaced only by a test that makes the registration fail.
    internal Func<CancellationToken, Action<object?>, object?, CancellationTokenRegistration> Watch { get; init; } =
        static (token, callback, state) => token.UnsafeRegister(callback, state);

    private async ValueTask<AdmissionSlot> WaitAsync(Waiter waiter, CancellationToken ct)
    {
        if (!ct.CanBeCanceled) return await waiter.Task;
        // A token cancelled in the instant between the check and here runs the callback inline, which leaves the queue
        // and cancels the wait.
        CancellationTokenRegistration registration;
        try
        {
            registration = Watch(ct, static state => ((Waiter)state!).Cancel(), waiter);
        }
        catch
        {
            // The waiter is already queued and nothing is left to take it out: it leaves here, or it would be handed a
            // place nobody claims. One that was granted a place in the meantime returns it.
            if (!Leave(waiter)) (await waiter.Task).Release();
            throw;
        }
        using (registration) return await waiter.Task;
    }

    // A slot is returned: while the limit has room the head of the queue is handed it (arrival order). The hand-off is
    // completed after the lock is left.
    internal void Release()
    {
        Waiter? granted = null;
        lock (_lock)
        {
            _active--;
            if (_waiters.First is { } head && _active < limit)
            {
                _waiters.RemoveFirst();
                head.Value.Node = null;
                _active++;
                granted = head.Value;
            }
        }
        granted?.Grant();
    }

    // Takes a waiter out of the queue when it is still in it (it was not granted); true when it was.
    private bool Leave(Waiter waiter)
    {
        lock (_lock)
        {
            if (waiter.Node is not { } node) return false;
            _waiters.Remove(node);
            waiter.Node = null;
            return true;
        }
    }

    private sealed class Waiter(Admission owner, CancellationToken token)
        : TaskCompletionSource<AdmissionSlot>(TaskCreationOptions.RunContinuationsAsynchronously)
    {
        // Non-null exactly while the waiter is in the queue (guarded by the owner's lock).
        internal LinkedListNode<Waiter>? Node { get; set; }

        internal void Grant() => TrySetResult(new AdmissionSlot(owner));

        internal void Cancel()
        {
            if (owner.Leave(this)) TrySetCanceled(token);
        }
    }
}

/// <summary>A slot of an <see cref="Admission"/>; releasing it twice returns it once.</summary>
internal sealed class AdmissionSlot
{
    private Admission? _admission;

    internal AdmissionSlot(Admission admission) => _admission = admission;

    internal void Release() => Interlocked.Exchange(ref _admission, null)?.Release();
}
