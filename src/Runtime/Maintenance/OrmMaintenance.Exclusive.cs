using System.Data.Common;

namespace Neemle.OrmLite;

public sealed partial class OrmMaintenance
{
    /// <summary>
    /// Takes exclusive access to the context's database in this process and, on an engine with a cross-process lock
    /// (PostgreSQL), against another process's acquisition. The call waits until the connections already in use have
    /// finished, while every caller that comes after it waits at the database's gate (reads, writes, units of work,
    /// maintenance, from any context on that database) until the returned scope is disposed or its own token is
    /// cancelled; nothing is refused and nothing is bounded. Databases that are not this one are not affected.
    /// <paramref name="request"/>'s <see cref="ExclusiveRequest.Timeout"/> and <paramref name="ct"/> are one token over
    /// the whole acquisition: when the timeout passes first the call throws <see cref="TimeoutException"/>, when the
    /// token is cancelled <see cref="OperationCanceledException"/>, and any other failure propagates unchanged; on every
    /// failure everything taken is given back. The caller must dispose the scope; one that is never disposed holds the
    /// database in this process until the process ends. Refused on a provider without
    /// <see cref="Capability.ExclusiveMaintenance"/>, and on a context whose data source is not the one
    /// <c>OrmLite.OpenAsync</c> composes, before any connection opens.
    /// </summary>
    public Task<ExclusiveScope> AcquireExclusiveAsync(
        ExclusiveRequest? request = null, CancellationToken ct = default)
    {
        request ??= new ExclusiveRequest();
        ValidateTimeout(request.Timeout);
        var port = Require(Capability.ExclusiveMaintenance, nameof(AcquireExclusiveAsync));
        if (_context.DataSource is not GatedDataSource gated)
            throw new InvalidOperationException(
                "AcquireExclusiveAsync needs the data source OrmLite.OpenAsync composes: a plain data source cannot take "
                + "part in the database gate, so exclusive access could not be promised.");
        return AcquireAsync(port, gated, request.Timeout, ct);
    }

    private async Task<ExclusiveScope> AcquireAsync(
        IMaintenanceProvider port, GatedDataSource gated, TimeSpan? timeout, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var enter = port.RenderExclusiveEnter();
        var exit = enter is null ? null : port.RenderExclusiveExit();
        var gate = gated.Gate;
        using var timeoutSource = timeout is { } limit ? new CancellationTokenSource(limit) : null;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutSource?.Token ?? default);
        var token = linked.Token;
        try
        {
            return await AcquireStepsAsync(gate, gated, enter, exit, token);
        }
        catch (OperationCanceledException) when (timeoutSource is { IsCancellationRequested: true }
            && !ct.IsCancellationRequested)
        {
            throw new TimeoutException("exclusive access was not granted within " + timeout + ".");
        }
    }

    // The acquisition in order, each step undone in reverse on a failure after it and the failure rethrown as the same
    // instance: serialize the acquirers of the database, open the scope's connection without entering the gate, take
    // the engine's cross-process lock on it, then raise the gate and wait for the leases in use to drain. There is no
    // writer-gate step (see RunAsync).
    private async Task<ExclusiveScope> AcquireStepsAsync(DatabaseGate gate, GatedDataSource gated, string? enter,
        string? exit, CancellationToken token)
    {
        var slot = await gate.SerializeAsync(token);
        DbConnection? connection = null;
        var entered = false;
        try
        {
            using (DbLane.Enter(DbLaneKind.Ops))
                connection = await gated.OpenExclusiveConnectionAsync(token);
            if (enter is not null)
            {
                // CommandTimeout 0: only the token bounds the wait for another session's lock.
                await CommandAsync(connection, enter, MaintenanceOperation.Exclusive, 0, Done, token);
                entered = true;
            }
            await gate.RaiseAndDrainAsync(token);
            return new ExclusiveScope(_context, gate, slot, connection, entered ? exit : null);
        }
        catch
        {
            await UndoAsync(connection, entered ? exit : null, slot);
            throw;
        }
    }

    // What a failed acquisition gives back, each in its own finally: the engine's exit command (a failure on a
    // connection that is gone is ignored), the connection (whose end also ends a session lock a cancelled enter may
    // have been granted), the serialization slot. The gate was lowered by the drain or never raised.
    private static async Task UndoAsync(DbConnection? connection, string? exit, IDisposable slot)
    {
        try
        {
            try
            {
                if (connection is not null && exit is not null)
                    await CommandAsync(connection, exit, MaintenanceOperation.Exclusive, null, Done,
                        CancellationToken.None);
            }
            catch (Exception failure) when (failure is DbException or InvalidOperationException)
            {
            }
            finally
            {
                if (connection is not null) await connection.DisposeAsync();
            }
        }
        finally
        {
            slot.Dispose();
        }
    }
}
