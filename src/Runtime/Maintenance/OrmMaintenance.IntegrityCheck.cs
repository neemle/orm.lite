using System.Data.Common;

namespace Neemle.OrmLite;

public sealed partial class OrmMaintenance
{
    /// <summary>
    /// Checks the integrity of the whole database. It reads only, so it takes no writer gate. Findings are a result
    /// (<see cref="MaintenanceStatus.IssuesFound"/>), not an exception.
    /// </summary>
    public Task<IntegrityCheckResult> CheckIntegrityAsync(
        IntegrityCheckRequest? request = null, CancellationToken ct = default)
    {
        request ??= new IntegrityCheckRequest();
        if (request.MaxFindings is < 1 or > IntegrityCheckRequest.MaxFindingsLimit)
            throw new ArgumentOutOfRangeException("MaxFindings", request.MaxFindings,
                "MaxFindings must be 1 to " + IntegrityCheckRequest.MaxFindingsLimit + ".");
        ValidateTimeout(request.Timeout);
        var port = Require(Capability.IntegrityCheck, nameof(CheckIntegrityAsync));
        var max = request.MaxFindings;
        var text = port.RenderIntegrityCheck(max);
        var timeout = CommandTimeoutSeconds(request.Timeout);
        return RunAsync(false, connection => IntegrityAsync(connection, port, text, timeout, max, ct), ct);
    }

    private static Task<IntegrityCheckResult> IntegrityAsync(
        DbConnection connection, IMaintenanceProvider port, string text, int? timeout, int max, CancellationToken ct) =>
        CommandAsync(connection, text, MaintenanceOperation.IntegrityCheck, timeout,
            reader => port.ReadIntegrityCheckAsync(reader, max, ct), ct);
}
