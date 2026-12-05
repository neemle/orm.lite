using System.Data.Common;

namespace Neemle.OrmLite;

/// <summary>
/// Exclusive access to one database for administrative operations, granted by
/// <see cref="OrmMaintenance.AcquireExclusiveAsync"/> and held until it is disposed. While it is held every other
/// participating caller of the database in this process waits at the database's gate (and, on an engine with a
/// cross-process lock, so does another process's acquisition). Run maintenance through <see cref="Maintenance"/>, which
/// uses the scope's own connection; any other ORM call on the database, including one from the holder's own flow, waits
/// like everyone else's.
/// </summary>
public sealed class ExclusiveScope : IAsyncDisposable
{
    private readonly DatabaseGate _gate;
    private readonly IDisposable _slot;
    private readonly DbConnection _connection;
    private readonly string? _exit;
    private readonly OrmMaintenance _maintenance;

    // One command at a time on the scope's one connection, and no disposal under a running command. It holds no
    // unmanaged resource (AvailableWaitHandle is never read), so it is never disposed.
    private readonly SemaphoreSlim _commands = new(1, 1);
    private int _disposed;

    internal ExclusiveScope(OrmContext context, DatabaseGate gate, IDisposable slot, DbConnection connection,
        string? exit)
    {
        _gate = gate;
        _slot = slot;
        _connection = connection;
        _exit = exit;
        _maintenance = new OrmMaintenance(context, this);
    }

    /// <summary>
    /// The context's maintenance commands, run on the scope's own connection without entering the database gate or the
    /// writer gate. Calls on one scope run one at a time: a call made while another runs waits for it (its own token
    /// cancels the wait and leaves the scope as it was) and then runs. Throws <see cref="ObjectDisposedException"/>
    /// once the scope is disposed, also for a call that was waiting when the disposal began (once the running call has
    /// ended). A call that does not leave the caller's context before its command (checkpoint, integrity check, every
    /// PostgreSQL operation) gives the scope's turn back where the caller's context runs the continuation, so await it
    /// from a context that does. The turn is also held while the call's diagnostics event is reported, so a sink must
    /// not wait for another call or the disposal of the same scope.
    /// </summary>
    public OrmMaintenance Maintenance => Live(_maintenance);

    internal DbConnection Connection => Live(_connection);

    // The only way a scope command runs. The state is read after the turn is taken, so a call that waited through a
    // disposal finds the scope disposed; the turn is given back when the command ends, whatever way it ends.
    internal async Task<T> RunAsync<T>(Func<DbConnection, Task<T>> run, bool dispatchBeforeIo, CancellationToken ct)
    {
        // The wait for the turn does not resume on the caller's context; what follows the command is the command's own.
        await _commands.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connection = Connection;
            // The scope's connection is read before the hop only to refuse a disposed scope; the synchronous driver
            // never runs on the caller.
            if (dispatchBeforeIo)
            {
                await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
                ct.ThrowIfCancellationRequested();
            }
            return await run(connection);
        }
        finally
        {
            _commands.Release();
        }
    }

    private T Live<T>(T value) =>
        Volatile.Read(ref _disposed) == 0 ? value : throw new ObjectDisposedException(nameof(ExclusiveScope));

    /// <summary>
    /// Ends the scope: the engine's exit command (a failure on a connection that is already gone is ignored), the
    /// connection, the gate, in that order, each in its own finally so one failing cannot skip the next. It first waits
    /// for the call that is running on the scope, if any (cancel that call's token or give it a Timeout to hurry it),
    /// so the exit command and the disposal of the connection never run under a command; a call made after the
    /// disposal began, or still waiting for its turn, throws <see cref="ObjectDisposedException"/> (a waiting call
    /// once the running call has ended). Safe to call more than once, and never bounded by the acquisition's timeout
    /// or token.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        // The process-wide state the scope holds (the raised gate, the slot) is released from here, so no await on this
        // path may return to the caller's context, which may never run it.
        await _commands.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await OrmMaintenance.EndAsync(_connection, _exit, _gate, _slot, null).ConfigureAwait(false);
        }
        finally
        {
            _commands.Release();
        }
    }
}
