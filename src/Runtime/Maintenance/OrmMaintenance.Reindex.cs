namespace Neemle.OrmLite;

public sealed partial class OrmMaintenance
{
    /// <summary>
    /// Rebuilds the indexes of one table, one index, or the whole database when the request names neither. Naming both
    /// throws <see cref="ArgumentException"/>.
    /// </summary>
    public Task ReindexAsync(ReindexRequest? request = null, CancellationToken ct = default)
    {
        request ??= new ReindexRequest();
        if (request.Table is not null && request.Index is not null)
            throw new ArgumentException("a REINDEX names a table or an index, not both.", nameof(request));
        ValidateTimeout(request.Timeout);
        var port = Require(Capability.Reindex, nameof(ReindexAsync));
        var text = port.RenderReindex(request.Table, request.Index);
        var timeout = CommandTimeoutSeconds(request.Timeout);
        return RunAsync(
            true,
            connection => TableScopeAsync(
                port, connection, request.Table, timeout,
                tx => CommandAsync(connection, text, MaintenanceOperation.Reindex, timeout, Done, ct, tx), ct),
            ct,
            dispatchBeforeIo: port.RequiresAsyncDispatch(MaintenanceOperation.Reindex));
    }
}
