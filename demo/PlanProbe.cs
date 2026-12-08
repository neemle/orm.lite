using System.Data.Common;
using Neemle.OrmLite;

namespace OrmLiteDemo;

// The plan of a compiled read, for the chapters that show an index is used (JsonKeyIndexDemo, CustomFieldsDemo).
// SQLite: EXPLAIN QUERY PLAN. PostgreSQL: EXPLAIN with sequential scans switched off for ONE transaction (SET LOCAL),
// because a small table would otherwise be scanned whatever indexes it has. SET LOCAL cannot outlive its transaction,
// so a pooled connection never goes back with the setting changed; the result says whether the setting, read on the
// same connection before and after, is the same and not off, so a chapter fails when it is not (ORML-412, S1).
internal static class PlanProbe
{
    internal static async Task<(string Plan, bool SeqScanRestored)> ExplainAsync(
        OrmContext db, bool sqlite, Statement statement)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        var before = sqlite ? "" : await ShowSeqScanAsync(connection);
        await using var transaction = sqlite ? null : await connection.BeginTransactionAsync();
        if (!sqlite) await RunAsync(connection, transaction, "SET LOCAL enable_seqscan = off");
        var plan = await ReadPlanAsync(connection, transaction, sqlite, statement);
        if (transaction is not null) await transaction.CommitAsync();
        var after = sqlite ? "" : await ShowSeqScanAsync(connection);
        return (plan, after == before && after != "off");
    }

    private static async Task<string> ShowSeqScanAsync(DbConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SHOW enable_seqscan";
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private static async Task RunAsync(DbConnection connection, DbTransaction? transaction, string sql)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string> ReadPlanAsync(
        DbConnection connection, DbTransaction? transaction, bool sqlite, Statement statement)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = (sqlite ? "EXPLAIN QUERY PLAN " : "EXPLAIN ") + statement.Text;
        foreach (var parameter in statement.Parameters)
        {
            var bound = command.CreateParameter();
            bound.ParameterName = "@" + parameter.Name;
            bound.Value = parameter.Value ?? DBNull.Value;
            command.Parameters.Add(bound);
        }
        var plan = new System.Text.StringBuilder();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) plan.Append(reader.GetValue(sqlite ? 3 : 0)).Append('\n');
        return plan.ToString();
    }
}
