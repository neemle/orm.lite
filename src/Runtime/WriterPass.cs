#nullable enable
using System.Threading;

namespace Neemle.OrmLite;

/// <summary>
/// The mark of the logical flow that holds a database's SQLite writer gate. A raised <see cref="DatabaseGate"/> admits
/// an entry of a flow whose pass is active for that gate until the grant, so that no flow ever waits at the raised gate
/// while it holds the writer gate: the lock order "writer gate, then connection" (owned writes, maintenance that writes)
/// and "connection, then writer gate" (units of work, borrowed writes) cannot then close a cycle through the acquirer.
/// The pass is a chain (the shape of <see cref="DbLaneScope"/>): each pass points at the nearest still-active one when
/// it begins, so the chain cannot grow, and an ended pass is skipped.
/// </summary>
internal sealed class WriterPass
{
    private static readonly AsyncLocal<WriterPass?> s_current = new();

    private readonly WriterPass? _previous;
    private int _active;

    private WriterPass(DatabaseGate gate, WriterPass? previous)
    {
        Gate = gate;
        _previous = previous;
    }

    internal DatabaseGate Gate { get; }

    /// <summary>
    /// Records the pass in the CALLER's execution context, so it must be called from a method that is not async (an
    /// async method would record it in a context that is discarded when the method returns), and the caller must open
    /// its connection in the same async method that awaited the writer gate: an async helper between the two loses
    /// the pass. The pass is inactive until <see cref="Activate"/>.
    /// </summary>
    internal static WriterPass Begin(DatabaseGate gate)
    {
        var held = s_current.Value;
        while (held is not null && Volatile.Read(ref held._active) == 0) held = held._previous;
        var pass = new WriterPass(gate, held);
        s_current.Value = pass;
        return pass;
    }

    /// <summary>The writer gate was granted: the pass is honoured from now until <see cref="End"/>.</summary>
    internal void Activate() => Volatile.Write(ref _active, 1);

    /// <summary>The writer gate was released, or never granted. Idempotent.</summary>
    internal void End() => Volatile.Write(ref _active, 0);

    /// <summary>Whether the calling flow holds an active pass for <paramref name="gate"/>.</summary>
    internal static bool Holds(DatabaseGate gate)
    {
        for (var pass = s_current.Value; pass is not null; pass = pass._previous)
            if (Volatile.Read(ref pass._active) == 1 && ReferenceEquals(pass.Gate, gate)) return true;
        return false;
    }
}
