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
    // True when the provider's driver runs this operation's I/O synchronously on the calling thread, so the runner
    // must leave the calling context before it. Internal and false by default: only the built-in SQLite provider
    // opts in, for VACUUM, ANALYZE and REINDEX; other providers and decorators keep their scheduling.
    internal bool RequiresAsyncDispatch(MaintenanceOperation operation) => false;

    /// <summary>The checkpoint command.</summary>
    string RenderCheckpoint() => throw Unsupported(nameof(RenderCheckpoint));

    /// <summary>
    /// The status the checkpoint answered; throws <see cref="MaintenanceUnexpectedResponseException"/> for an answer
    /// the provider does not recognise. It reads only <paramref name="reader"/> and runs no statement of its own on the
    /// connection: the command's diagnostic event covers this read.
    /// </summary>
    ValueTask<MaintenanceStatus> ReadCheckpointAsync(DbDataReader reader, CancellationToken ct) =>
        throw Unsupported(nameof(ReadCheckpointAsync));

    /// <summary>
    /// True when VACUUM runs after the provider's checkpoint, under the same gate entry and on the same connection.
    /// </summary>
    bool CheckpointsBeforeVacuum => false;

    /// <summary>VACUUM of the whole database.</summary>
    string RenderVacuum() => throw Unsupported(nameof(RenderVacuum));

    /// <summary>ANALYZE of <paramref name="table"/>, or of the whole database when it is null.</summary>
    string RenderAnalyze(EntityDescriptor? table) => throw Unsupported(nameof(RenderAnalyze));

    /// <summary>
    /// A statement that fails natively when <paramref name="table"/> does not exist, run before the table-scope ANALYZE
    /// (only <c>AnalyzeAsync</c> calls it; <c>ReindexAsync</c> does not yet), under the same gate entry on the same
    /// connection and not as a Maintenance event; null (the default) means the operation's own command already fails for a
    /// missing table. A provider that decorates another and forwards this port must forward this member too, or it
    /// silently loses the check.
    /// </summary>
    string? RenderTableProbe(EntityDescriptor table) => null;

    /// <summary>
    /// REINDEX of <paramref name="table"/>, of <paramref name="index"/>, or of the whole database when both are null.
    /// </summary>
    string RenderReindex(EntityDescriptor? table, IndexDescriptor? index) =>
        throw Unsupported(nameof(RenderReindex));

    /// <summary>
    /// The integrity check of the whole database, reporting at least <paramref name="maxFindings"/> + 1 findings when
    /// there are that many.
    /// </summary>
    string RenderIntegrityCheck(int maxFindings) => throw Unsupported(nameof(RenderIntegrityCheck));

    /// <summary>
    /// The result the integrity check answered, keeping the first <paramref name="maxFindings"/> findings; throws
    /// <see cref="MaintenanceUnexpectedResponseException"/> for an answer the provider does not recognise. It reads only
    /// <paramref name="reader"/> and runs no statement of its own on the connection: the command's diagnostic event
    /// covers this read.
    /// </summary>
    ValueTask<IntegrityCheckResult> ReadIntegrityCheckAsync(
        DbDataReader reader, int maxFindings, CancellationToken ct) =>
        throw Unsupported(nameof(ReadIntegrityCheckAsync));

    /// <summary>
    /// The command that makes an exclusive scope's session the only one of this database holding the engine's
    /// cross-process lock (it waits while another session holds it), or null when the engine has none, which gives an
    /// in-process-only scope. The scope runs it on its own connection and keeps that connection until it ends.
    /// </summary>
    string? RenderExclusiveEnter() => null;

    /// <summary>The command that releases what <see cref="RenderExclusiveEnter"/> took, or null.</summary>
    string? RenderExclusiveExit() => null;

    private static NotSupportedException Unsupported(string member) =>
        new("this maintenance provider does not implement " + member + ".");
}
