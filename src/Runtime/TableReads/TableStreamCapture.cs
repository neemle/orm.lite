namespace Neemle.OrmLite;

// The cold stream of a table by name. The statement of a stream is written from the catalogue's column list and the catalogue
// may be read only on the stream's own lease, so nothing is compiled here: the snapshot holds a prepare step that each
// enumeration runs on its own connection at its first advance (StreamCursor), and the plan lives on that cursor alone.
internal static class TableStreamCapture
{
    internal static QueryStream<TableRow> Capture(
        StatementSite site, UnitOfWork? unit, string table, TableReadOptions? options, CancellationToken ct)
    {
        var port = TableReadRequest.Validate(site.Provider, table, options);
        options = Frozen(options);
        if (site.DataSource is GatedDataSource gate && !ReferenceEquals(gate.Provider, site.Provider))
            throw new QueryStreamException(QueryStreamError.ResourceMismatch);
        // A unit stream borrows the unit's connection and has no data source: the cursor reads the binding's data source
        // only when nothing is borrowed.
        var binding = new StreamBinding(site.DataSource!, site.Provider);
        var borrowed = site.Connection is { } connection ? new StreamBorrowed(connection, site.Transaction, unit) : null;
        var snapshot = new StreamReadSnapshot<TableRow>(
            async (connection, transaction, token) =>
            {
                try
                {
                    var plan = await TableReadPlanner.PlanAsync(site, port, table, options, connection, transaction, token);
                    return new StreamPrepared<TableRow>(plan.Statement, plan.Map);
                }
                catch (TableReadException refusal)
                {
                    throw new QueryStreamException(QueryStreamError.InvalidRequest, cause: refusal);
                }
            },
            binding, borrowed);
        return new QueryStream<TableRow>(snapshot, ct);
    }

    // The stream is cold and plans at its first advance, so what the caller handed in is copied here: a list the caller changes
    // after the call must not change the statement of this stream.
    private static TableReadOptions? Frozen(TableReadOptions? options) =>
        options is null
            ? null
            : new TableReadOptions { Where = options.Where, OrderBy = options.OrderBy?.ToArray(), Limit = options.Limit, Offset = options.Offset };
}
