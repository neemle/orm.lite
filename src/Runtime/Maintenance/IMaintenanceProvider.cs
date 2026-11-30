using System.Data.Common;

namespace Neemle.OrmLite;

/// <summary>
/// The optional provider port behind <see cref="OrmContext.Maintenance"/>: the only place that knows the engine. The
/// provider renders each command and reads its answer; the core runs it. A provider that does not implement the port,
/// or declares an operation's capability <see cref="Support.None"/>, has the operation refused with
/// <see cref="CapabilityNotSupportedException"/> before any connection opens, so these defaults are never reached.
/// </summary>
public interface IMaintenanceProvider
{
    /// <summary>The checkpoint command.</summary>
    string RenderCheckpoint() => throw Unsupported(nameof(RenderCheckpoint));

    /// <summary>
    /// The status the checkpoint answered; throws <see cref="MaintenanceUnexpectedResponseException"/> for an answer the
    /// provider does not recognise.
    /// </summary>
    ValueTask<MaintenanceStatus> ReadCheckpointAsync(DbDataReader reader, CancellationToken ct) =>
        throw Unsupported(nameof(ReadCheckpointAsync));

    private static NotSupportedException Unsupported(string member) =>
        new("this maintenance provider does not implement " + member + ".");
}
