using System.Data.Common;

namespace Neemle.OrmLite;

// The buffered whole-row read. The arguments are refused synchronously (the member is not async), then ONE connection does the
// whole job: the plan (the catalogue) and the data statement run on it, so a database gate or admission is taken once per
// call. On a context the connection is leased here and returned on every ending; on a unit of work it is the unit's own
// connection and transaction, with no lease taken.
internal static class TableReader
{
    internal static Task<TableReadResult> Read(StatementSite site, string table, TableReadOptions? options, CancellationToken ct)
    {
        var port = TableReadRequest.Validate(site.Provider, table, options);
        return site.Connection is { } connection
            ? ReadOnAsync(site, port, table, options, connection, site.Transaction, ct)
            : ReadLeasedAsync(site, port, table, options, ct);
    }

    private static async Task<TableReadResult> ReadLeasedAsync(
        StatementSite site, ITableReads port, string table, TableReadOptions? options, CancellationToken ct)
    {
        await using var connection = await site.DataSource!.OpenConnectionAsync(ct);
        return await ReadOnAsync(site, port, table, options, connection, null, ct);
    }

    private static async Task<TableReadResult> ReadOnAsync(
        StatementSite site, ITableReads port, string table, TableReadOptions? options, DbConnection connection,
        DbTransaction? transaction, CancellationToken ct)
    {
        var plan = await TableReadPlanner.PlanAsync(site, port, table, options, connection, transaction, ct);
        await using var command = StatementCommand.Create(site.DataSource!, connection, transaction, plan.Statement);
        var rows = new List<TableRow>();
        await using var reader = await command.RunReaderAsync(plan.Statement.Kind, ct);
        // The token is looked at before each row as well as passed on to the read, so a cancelled call never maps another row.
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (!await reader.ReadAsync(ct)) break;
            rows.Add(plan.Map(reader));
        }
        return new TableReadResult(plan.Schema, rows);
    }
}
