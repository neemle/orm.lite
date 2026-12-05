using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteProvider : IMaintenanceProvider
{
    private const string MainSchema = "main";

    // SQLITE_ERROR, the code of the native "no such table".
    private const int NoSuchTableCode = 1;

    // The driver runs these three writes synchronously and busy-waits, so the runner hops off the caller first.
    bool IMaintenanceProvider.RequiresAsyncDispatch(MaintenanceOperation operation) =>
        operation is MaintenanceOperation.Vacuum or MaintenanceOperation.Analyze or MaintenanceOperation.Reindex;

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

    /// <summary>SQLite checkpoints the log before VACUUM, so VACUUM does not grow it.</summary>
    public bool CheckpointsBeforeVacuum => true;

    /// <summary><c>VACUUM</c>.</summary>
    public string RenderVacuum() => new SqlWriter().Atom("VACUUM").ToString();

    /// <summary><c>ANALYZE main</c>, or <c>ANALYZE main.&lt;table&gt;</c>.</summary>
    public string RenderAnalyze(EntityDescriptor? table) =>
        Qualified(new SqlWriter().Atom("ANALYZE").Atom(MainSchema), table, null);

    /// <summary>
    /// SQLite resolves <c>ANALYZE main.&lt;name&gt;</c> and <c>REINDEX main.&lt;name&gt;</c> to an index of that name
    /// when no such table exists, and a query against the name resolves an eponymous virtual table such as
    /// <c>json_each</c> and needs the target to be queryable. So this opens one <c>BEGIN IMMEDIATE</c> transaction (the
    /// driver's own begin), which holds the write reservation across the check and the statement, and tests the main
    /// catalog for a table or view row of the name (ASCII-case-insensitive, as SQLite resolves identifiers, the name
    /// bound as a parameter). No row throws <see cref="SqliteException"/> "no such table" after the transaction is
    /// disposed; a failure of the check disposes it too and rethrows the same instance.
    /// </summary>
    public async ValueTask<DbTransaction?> BeginTableScopeAsync(
        DbConnection connection, EntityDescriptor table, int? commandTimeoutSeconds, CancellationToken ct)
    {
        var transaction = await connection.BeginTransactionAsync(ct);
        try
        {
            await RequireTableAsync(connection, transaction, table, commandTimeoutSeconds, ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    // The catalog row test, one command in the guard transaction: the same name the quoted ANALYZE and REINDEX name, as
    // a parameter. The block ends before the throw.
    private static async Task RequireTableAsync(
        DbConnection connection, DbTransaction transaction, EntityDescriptor table, int? timeout, CancellationToken ct)
    {
        object? found;
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = SqliteMaintenanceDataLiterals.TableExists;
            if (timeout is { } seconds) command.CommandTimeout = seconds;
            var name = command.CreateParameter();
            name.ParameterName = SqliteMaintenanceDataLiterals.TableParameter;
            name.Value = table.Table;
            command.Parameters.Add(name);
            found = await command.ExecuteScalarAsync(ct);
        }
        if (found is null)
            throw new SqliteException(
                "SQLite Error 1: 'no such table: " + MainSchema + "." + table.Table + "'.", NoSuchTableCode);
    }

    /// <summary><c>REINDEX</c>, <c>REINDEX main.&lt;table&gt;</c> or <c>REINDEX main.&lt;index&gt;</c>.</summary>
    public string RenderReindex(EntityDescriptor? table, IndexDescriptor? index) =>
        table is null && index is null
            ? new SqlWriter().Atom("REINDEX").ToString()
            : Qualified(new SqlWriter().Atom("REINDEX").Atom(MainSchema), table, index);

    /// <summary><c>PRAGMA integrity_check(N+1); PRAGMA foreign_key_check;</c>.</summary>
    public string RenderIntegrityCheck(int maxFindings) =>
        new SqlWriter().Atom("PRAGMA").Func("integrity_check").Int((long)maxFindings + 1).Close().Semicolon()
            .Atom("PRAGMA").Atom("foreign_key_check").Semicolon().ToString();

    /// <summary>
    /// Two result sets: integrity_check's one <c>ok</c> row or its message rows, then foreign_key_check's rows (table,
    /// rowid, parent, fkid), each rendered as one sentence. The first <paramref name="maxFindings"/> findings are kept;
    /// a finding past them is checked and counted, never rendered, and a foreign-key row past them has its cells
    /// checked by type only, never read. A missing set, no rows in the first, <c>ok</c> mixed with messages, or other
    /// columns or types are unexpected.
    /// </summary>
    public async ValueTask<IntegrityCheckResult> ReadIntegrityCheckAsync(
        DbDataReader reader, int maxFindings, CancellationToken ct)
    {
        const MaintenanceOperation op = MaintenanceOperation.IntegrityCheck;
        var findings = new List<IntegrityFinding>();
        var total = 0;
        bool Keep() => total++ < maxFindings;

        if (reader.FieldCount != 1)
            throw new MaintenanceUnexpectedResponseException(op,
                "integrity_check: expected 1 column, got " + reader.FieldCount + ".");
        var rows = 0;
        var sound = false;
        while (await reader.ReadAsync(ct))
        {
            rows++;
            var text = Text(reader, 0, op);
            if (text == SqliteMaintenanceDataLiterals.Sound) sound = true;
            else if (Keep()) findings.Add(new IntegrityFinding(text));
        }
        if (rows == 0)
            throw new MaintenanceUnexpectedResponseException(op, "integrity_check: expected rows, got none.");
        if (sound && rows > 1)
            throw new MaintenanceUnexpectedResponseException(op, "integrity_check: ok mixed with messages.");
        if (!await reader.NextResultAsync(ct))
            throw new MaintenanceUnexpectedResponseException(op, "foreign_key_check: the result set is missing.");
        if (reader.FieldCount != 4)
            throw new MaintenanceUnexpectedResponseException(op,
                "foreign_key_check: expected 4 columns, got " + reader.FieldCount + ".");
        while (await reader.ReadAsync(ct))
        {
            // Every row's cells are checked by type, which decodes nothing; only a kept row's values are read.
            IsText(reader, 0, op);
            if (!reader.IsDBNull(1)) IsInteger(reader, 1, op);
            IsText(reader, 2, op);
            IsInteger(reader, 3, op);
            if (!Keep()) continue;
            findings.Add(new IntegrityFinding(reader.GetString(0)
                + (reader.IsDBNull(1) ? ""
                    : SqliteMaintenanceDataLiterals.Row + reader.GetInt64(1).ToString(CultureInfo.InvariantCulture))
                + SqliteMaintenanceDataLiterals.References + reader.GetString(2)
                + SqliteMaintenanceDataLiterals.ForeignKey + reader.GetInt64(3).ToString(CultureInfo.InvariantCulture)
                + SqliteMaintenanceDataLiterals.End));
        }
        if (await reader.NextResultAsync(ct))
            throw new MaintenanceUnexpectedResponseException(op, "expected two result sets, got more.");
        return new IntegrityCheckResult(
            total == 0 ? MaintenanceStatus.Completed : MaintenanceStatus.IssuesFound, findings, total > maxFindings);
    }

    private static long Integer(DbDataReader reader, int ordinal, MaintenanceOperation op) =>
        reader.GetValue(ordinal) is long value
            ? value
            : throw new MaintenanceUnexpectedResponseException(op, "column " + ordinal + " is not an integer.");

    // The type checks of Integer and Text, answered from the current row's storage class without reading its value.
    private static void IsInteger(DbDataReader reader, int ordinal, MaintenanceOperation op)
    {
        if (reader.IsDBNull(ordinal) || reader.GetFieldType(ordinal) != typeof(long))
            throw new MaintenanceUnexpectedResponseException(op, "column " + ordinal + " is not an integer.");
    }

    private static void IsText(DbDataReader reader, int ordinal, MaintenanceOperation op)
    {
        if (reader.IsDBNull(ordinal) || reader.GetFieldType(ordinal) != typeof(string))
            throw new MaintenanceUnexpectedResponseException(op, "column " + ordinal + " is not text.");
    }

    private static string Text(DbDataReader reader, int ordinal, MaintenanceOperation op) =>
        reader.GetValue(ordinal) is string value
            ? value
            : throw new MaintenanceUnexpectedResponseException(op, "column " + ordinal + " is not text.");

    // <writer> or <writer>.<table> or <writer>.<index>, each named exactly as every other statement of the provider
    // names it.
    private string Qualified(SqlWriter sql, EntityDescriptor? table, IndexDescriptor? index) =>
        table is not null ? TableName(sql, table).ToString()
        : index is not null ? sql.Dot().Ident(index.Name).ToString()
        : sql.ToString();

    // .<table>, the one place the ANALYZE and the REINDEX name a table.
    private SqlWriter TableName(SqlWriter sql, EntityDescriptor table) =>
        sql.Dot().Attach(CreateSerializer().Fragment(new TableRef(table.Table)));
}
