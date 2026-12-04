namespace Neemle.OrmLite;

public sealed partial class OrmMaintenance
{
    /// <summary>
    /// Refreshes the planner statistics of one table, or of the whole database when the request names none.
    /// </summary>
    public Task AnalyzeAsync(AnalyzeRequest? request = null, CancellationToken ct = default)
    {
        request ??= new AnalyzeRequest();
        ValidateTimeout(request.Timeout);
        var port = Require(Capability.Analyze, nameof(AnalyzeAsync));
        var text = port.RenderAnalyze(request.Table);
        var probe = request.Table is { } table ? port.RenderTableProbe(table) : null;
        var timeout = CommandTimeoutSeconds(request.Timeout);
        return RunAsync(
            true,
            async connection =>
            {
                if (probe is not null)
                {
                    await ProbeAsync(connection, probe, timeout, ct);
                    ct.ThrowIfCancellationRequested();
                }
                return await CommandAsync(connection, text, MaintenanceOperation.Analyze, timeout, Done, ct);
            },
            ct,
            dispatchBeforeIo: port.RequiresAsyncDispatch(MaintenanceOperation.Analyze));
    }
}
