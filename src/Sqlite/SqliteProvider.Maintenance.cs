using System.Data.Common;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteProvider : IMaintenanceProvider
{
    /// <summary><c>PRAGMA wal_checkpoint(TRUNCATE)</c>.</summary>
    public string RenderCheckpoint() =>
        new SqlWriter().Atom("PRAGMA").Func("wal_checkpoint").Attach("TRUNCATE").Close().ToString();

    /// <summary>
    /// The one result set of one row (busy, log, checkpointed) of <c>wal_checkpoint</c>: busy=1 is Busy; busy=0 with
    /// every log frame checkpointed is Completed (-1/-1 on a database not in WAL mode included). Anything else is
    /// unexpected.
    /// </summary>
    public async ValueTask<MaintenanceStatus> ReadCheckpointAsync(DbDataReader reader, CancellationToken ct)
    {
        if (reader.FieldCount != 3)
            throw new MaintenanceUnexpectedResponseException(MaintenanceOperation.Checkpoint,
                "expected 3 columns, got " + reader.FieldCount + ".");
        if (!await reader.ReadAsync(ct))
            throw new MaintenanceUnexpectedResponseException(MaintenanceOperation.Checkpoint,
                "expected one row, got none.");
        var busy = Integer(reader, 0, MaintenanceOperation.Checkpoint);
        var log = Integer(reader, 1, MaintenanceOperation.Checkpoint);
        var checkpointed = Integer(reader, 2, MaintenanceOperation.Checkpoint);
        if (await reader.ReadAsync(ct))
            throw new MaintenanceUnexpectedResponseException(MaintenanceOperation.Checkpoint,
                "expected one row, got more.");
        if (await reader.NextResultAsync(ct))
            throw new MaintenanceUnexpectedResponseException(MaintenanceOperation.Checkpoint,
                "expected one result set, got more.");
        return busy switch
        {
            1 => MaintenanceStatus.Busy,
            0 when log == checkpointed => MaintenanceStatus.Completed,
            _ => throw new MaintenanceUnexpectedResponseException(
                MaintenanceOperation.Checkpoint,
                "busy=" + busy + ", log=" + log + ", checkpointed=" + checkpointed + "."),
        };
    }

    private static long Integer(DbDataReader reader, int ordinal, MaintenanceOperation op) =>
        reader.GetValue(ordinal) is long value
            ? value
            : throw new MaintenanceUnexpectedResponseException(op, "column " + ordinal + " is not an integer.");
}
