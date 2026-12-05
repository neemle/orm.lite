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
    /// failure everything taken is given back (a failure of that clean-up never replaces the original one, and the
    /// clean-up itself is cut after the timeout or five seconds, whichever is shorter). The caller must dispose the scope; one that is never disposed holds the
    /// database in this process until the process ends. Refused on a provider without
    /// <see cref="Capability.ExclusiveMaintenance"/>, and on a context whose data source is not the one
    /// <c>OrmLite.OpenAsync</c> composes, before any connection opens. A timeout must be positive and at most 49 days
    /// (<c>uint.MaxValue - 1</c> milliseconds, what a <see cref="CancellationTokenSource"/> accepts); leave it null to
    /// wait until the token is cancelled.
    /// </summary>
    public Task<ExclusiveScope> AcquireExclusiveAsync(
        ExclusiveRequest? request = null, CancellationToken ct = default)
    {
        // A scope's own Maintenance that outlived its scope refuses before anything else.
        _ = _scope?.Connection;
        request ??= new ExclusiveRequest();
        ValidateTimeout(request.Timeout);
        ValidateExclusiveTimeout(request.Timeout);
        var port = Require(Capability.ExclusiveMaintenance, nameof(AcquireExclusiveAsync));
        if (_context.DataSource is not GatedDataSource gated)
            throw new InvalidOperationException(
                "AcquireExclusiveAsync needs the data source OrmLite.OpenAsync composes: a plain data source cannot take "
                + "part in the database gate, so exclusive access could not be promised.");
        return AcquireAsync(port, gated, request.Timeout, ct);
    }

    // The longest wait a CancellationTokenSource can be given; the constructor must never be the one to refuse.
    private static readonly TimeSpan s_longestTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    // What a failed acquisition's clean-up may take: the request's timeout, but never more than this.
    private static readonly TimeSpan s_cleanupCeiling = TimeSpan.FromSeconds(5);

    private static void ValidateExclusiveTimeout(TimeSpan? timeout)
    {
        if (timeout is { } given && given > s_longestTimeout)
            throw new ArgumentOutOfRangeException("Timeout", given,
                "an exclusive timeout can be at most " + s_longestTimeout + " (about 49 days); leave it null to wait "
                + "until the token is cancelled.");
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
            return await AcquireStepsAsync(gate, gated, enter, exit, timeout, token);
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
        string? exit, TimeSpan? timeout, CancellationToken token)
    {
        var slot = await gate.SerializeAsync(token);
        DbConnection? connection = null;
        var enterIssued = false;
        try
        {
            using (DbLane.Enter(DbLaneKind.Ops))
                connection = await gated.OpenExclusiveConnectionAsync(token);
            if (enter is not null)
            {
                // From the moment the command is sent the lock is uncertain, whatever the command later answers or
                // throws (a cancelled wait can still be granted by the server), so the exit is owed from here.
                enterIssued = true;
                // CommandTimeout 0: only the token bounds the wait for another session's lock.
                await CommandAsync(connection, enter, MaintenanceOperation.Exclusive, 0, Done, token);
            }
            await gate.RaiseAndDrainAsync(token);
            return new ExclusiveScope(_context, gate, slot, connection, enterIssued ? exit : null);
        }
        catch
        {
            await EndAsync(connection, enterIssued ? exit : null, gate, slot,
                timeout is { } limit && limit < s_cleanupCeiling ? limit : s_cleanupCeiling);
            throw;
        }
    }

    // What ends an acquisition or a scope, shared by the undo of a failed acquisition and ExclusiveScope.DisposeAsync,
    // in this order and each in its own finally so one failing cannot skip the next: the engine's exit command (a
    // failure on a connection that is gone is ignored), the connection (whose end, on the scope's own session, also ends
    // a session lock), the gate lowered, the serialization slot released last. With a `bound` (the undo) the exit runs
    // under a token of its own that fires after the bound, never the acquisition's token, and every failure is swallowed
    // once all of it has run, so the caller rethrows the original exception; without one (the disposal) the exit is not
    // bounded and a failure other than the exit's own propagates.
    internal static async ValueTask EndAsync(
        DbConnection? connection, string? exit, DatabaseGate gate, IDisposable slot, TimeSpan? bound)
    {
        var undo = bound is not null;
        using var cleanup = bound is { } limit ? new CancellationTokenSource(limit) : null;
        try
        {
            try
            {
                try
                {
                    if (connection is not null && exit is not null)
                        await CommandAsync(connection, exit, MaintenanceOperation.Exclusive, null, Done,
                            cleanup?.Token ?? CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception failure) when (undo || failure is DbException or InvalidOperationException)
                {
                }
                finally
                {
                    if (connection is not null) await DisposedAsync(connection, undo).ConfigureAwait(false);
                }
            }
            finally
            {
                gate.Lower();
            }
        }
        finally
        {
            slot.Dispose();
        }
    }

    private static async ValueTask DisposedAsync(DbConnection connection, bool swallow)
    {
        try { await connection.DisposeAsync().ConfigureAwait(false); }
        catch when (swallow) { }
    }
}
