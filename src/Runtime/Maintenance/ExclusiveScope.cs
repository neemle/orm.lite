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
    /// writer gate. Calls on one scope run one at a time. Throws <see cref="ObjectDisposedException"/> once the scope is
    /// disposed.
    /// </summary>
    public OrmMaintenance Maintenance => Live(_maintenance);

    internal DbConnection Connection => Live(_connection);

    private T Live<T>(T value) =>
        Volatile.Read(ref _disposed) == 0 ? value : throw new ObjectDisposedException(nameof(ExclusiveScope));

    /// <summary>
    /// Ends the scope: the engine's exit command (a failure on a connection that is already gone is ignored), the
    /// connection, the gate, in that order, each in its own finally so one failing cannot skip the next. Safe to call
    /// more than once, and never bounded by the acquisition's timeout or token.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try
        {
            try
            {
                if (_exit is not null)
                    await OrmMaintenance.CommandAsync(_connection, _exit, MaintenanceOperation.Exclusive, null,
                        OrmMaintenance.Done, CancellationToken.None);
            }
            catch (Exception failure) when (failure is DbException or InvalidOperationException)
            {
            }
            finally
            {
                await _connection.DisposeAsync();
            }
        }
        finally
        {
            try { _gate.Lower(); }
            finally { _slot.Dispose(); }
        }
    }
}
