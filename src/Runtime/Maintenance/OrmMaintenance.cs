using System.Data.Common;

namespace Neemle.OrmLite;

/// <summary>
/// Explicit, database-neutral maintenance for one <see cref="OrmContext"/>. Every call runs one shape: the request is
/// validated, the capability is checked (an unsupported operation throws <see cref="CapabilityNotSupportedException"/>
/// before any connection opens), an operation that writes takes the writer gate exactly as an ordinary ORM write does,
/// the provider's command runs on its own Ops-lane connection outside any transaction with the token and the
/// request's timeout passed to the driver, and the provider reads the answer. The one exception is the table-scope
/// ANALYZE and REINDEX of a provider that opens a guard transaction (SQLite's does), which run inside it. Any
/// exception propagates unchanged; an answer the provider does not recognise throws
/// <see cref="MaintenanceUnexpectedResponseException"/>.
/// </summary>
public sealed partial class OrmMaintenance
{
    private readonly OrmContext _context;
    private readonly ExclusiveScope? _scope;

    internal OrmMaintenance(OrmContext context) => _context = context;

    // The maintenance of one exclusive scope: the same commands, run on the scope's own connection.
    internal OrmMaintenance(OrmContext context, ExclusiveScope scope)
    {
        _context = context;
        _scope = scope;
    }

    private static void ValidateTimeout(TimeSpan? timeout)
    {
        if (timeout is { } given && given <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException("Timeout", given,
                "a maintenance timeout must be positive; leave it null for the driver's default.");
    }

    // The request's timeout as the driver's CommandTimeout: whole seconds, rounded up exactly in ticks, at most
    // int.MaxValue.
    private static int? CommandTimeoutSeconds(TimeSpan? timeout) =>
        timeout is { Ticks: var ticks }
            ? (int)Math.Min(int.MaxValue,
                ticks / TimeSpan.TicksPerSecond + (ticks % TimeSpan.TicksPerSecond == 0 ? 0 : 1))
            : null;

    private IMaintenanceProvider Require(Capability capability, string method)
    {
        if (_context.Provider is not IMaintenanceProvider port
            || _context.Provider.Capabilities.Of(capability) == Support.None)
            throw new CapabilityNotSupportedException(_context.Provider.Id, method, capability);
        return port;
    }

    // The writer gate (for an operation that writes), then one Ops-lane connection with no transaction; everything is
    // released by `await using` whatever happens, connection then lane then writer. The blocks end before the return,
    // so no return leaves a finally that awaits.
    private async Task<T> RunAsync<T>(
        bool writes, Func<DbConnection, Task<T>> run, CancellationToken ct, bool dispatchBeforeIo = false)
    {
        ct.ThrowIfCancellationRequested();
        // An exclusive scope's commands run on the scope's connection, one at a time, and enter neither the writer gate
        // nor the database gate: the database gate already excludes every in-process caller that takes part, the writer
        // gate is in-process only, and a holder that took it would wait on an ordinary write that holds it. The units
        // of work that began before the acquisition and the writes that hold the writer gate are let through the raised
        // gate by their writer pass until the grant, so the drain never waits for a flow that waits for the acquirer.
        // The scope's task is awaited without the caller's context: a call that hops (ORML-305) has left that context
        // before its I/O and must not come back to it through this await.
        if (_scope is not null) return await _scope.RunAsync(run, dispatchBeforeIo, ct).ConfigureAwait(false);
        T result;
        // A write that starts after an acquisition began waits for its scope holding nothing, then queues for the
        // writer gate; EnterWriteAsync is awaited here, in the method that opens the connection (the writer pass).
        if (writes) await GateCheck.WaitAsync(_context.DataSource, ct);
        await using (var writer = writes ? await _context.Provider.EnterWriteAsync(_context.DataSource, ct) : null)
        {
            // The writer pass stays in this async frame; the hop comes after it and before the lane, the open and any
            // I/O. ForceYielding makes the completed await suspend; with no ContinueOnCapturedContext the continuation
            // runs on the thread pool, never back in the caller's SynchronizationContext or scheduler, and the
            // ExecutionContext (the writer pass included) still flows. The token is checked again before the first I/O;
            // the writer is released on a throw.
            if (dispatchBeforeIo)
            {
                await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
                ct.ThrowIfCancellationRequested();
            }
            using var lane = DbLane.Enter(DbLaneKind.Ops);
            await using (var connection = await _context.DataSource.OpenConnectionAsync(ct))
                result = await run(connection);
        }
        return result;
    }

    // One command through the diagnosed path: one Maintenance event tagged with the operation, covering the execution,
    // the provider's read of the answer and the reader's disposal. The command is disposed after the statement. The
    // blocks end before the return, as in RunAsync.
    internal static async Task<T> CommandAsync<T>(
        DbConnection connection, string text, MaintenanceOperation operation, int? timeout,
        Func<DbDataReader, ValueTask<T>> read, CancellationToken ct, DbTransaction? transaction = null)
    {
        T result;
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = text;
            if (transaction is not null) command.Transaction = transaction;
            if (timeout is { } seconds) command.CommandTimeout = seconds;
            result = await command.RunMaintenanceAsync(operation, read, ct);
        }
        return result;
    }

    // The guard of a table-scope operation: the provider's transaction, which verifies the table and holds the write
    // reservation, is opened first; the command is associated with it and runs inside it, and the caller's token is
    // checked once more before it. The commit ignores the token: the command has already run and been reported, so
    // abandoning it would throw for a completed operation. A transaction left uncommitted (a throw, a cancellation)
    // is rolled back by its disposal. A null table or a port that answers no transaction runs the command alone. The
    // block ends before the return, as in RunAsync.
    private static async Task<T> TableScopeAsync<T>(
        IMaintenanceProvider port, DbConnection connection, EntityDescriptor? table, int? timeout,
        Func<DbTransaction?, Task<T>> run, CancellationToken ct)
    {
        var scope = table is null ? null : await port.BeginTableScopeAsync(connection, table, timeout, ct);
        if (scope is null) return await run(null);
        T result;
        await using (scope)
        {
            ct.ThrowIfCancellationRequested();
            result = await run(scope);
            await scope.CommitAsync(CancellationToken.None);
        }
        return result;
    }

    // A command whose answer carries nothing to read: success is the absence of an exception.
    internal static readonly Func<DbDataReader, ValueTask<bool>> Done = static _ => ValueTask.FromResult(true);
}
