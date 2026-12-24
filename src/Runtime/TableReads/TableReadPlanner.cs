using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// What a whole-row read decided from the catalogue: the columns, the one data statement and how a row of it is read.
internal sealed record TablePlan(TableSchema Schema, Statement Statement, Func<DbDataReader, TableRow> Map);

// The one core behind the buffered read and the stream of a table by name. It runs on the connection it is given (the
// read's own lease, or a unit's connection) and makes each refusal before the one data statement exists, in this order: the
// table must be a table of the catalogue, every column of it must be one the provider maps, every column the predicate or
// the order names must be one of the table. The column list of the statement is the catalogue's, never the caller's.
internal static class TableReadPlanner
{
    internal static async Task<TablePlan> PlanAsync(
        StatementSite site, ITableReads port, string table, TableReadOptions? options, DbConnection connection,
        DbTransaction? transaction, CancellationToken ct)
    {
        var catalog = site.Provider.CreateCatalog(connection, transaction);
        if (!await catalog.TableExistsAsync(table, ct))
            throw new TableReadException(TableReadError.UnknownTable, table, null,
                $"there is no table named '{table}' (the name is absent, a view or an object of the engine); nothing was read.");
        var columns = await catalog.ColumnsAsync(table, ct);
        if (OrmMeta.VersionedOf(table, port.Names) is not null)
            columns = [.. columns.Where(c => !VersionedWrite.Hidden.Contains(c.Name, port.Names))];
        var plans = await port.PlanColumnsAsync(table, columns, connection, transaction, ct);
        var schema = new TableSchema(table, [.. plans.Select(p => p.Info)], port.Names);
        var tree = Tree(schema, options);
        var statement = TypedStatements.Compiled(site, tree, writes: false);
        return new TablePlan(schema, statement, RowMap(schema, plans));
    }

    private static Select Tree(TableSchema schema, TableReadOptions? options)
    {
        var table = schema.Table;
        if (options?.Where is { } predicate)
            foreach (var column in TableReadRequest.Columns(predicate))
                Known(schema, column.Column);
        var terms = new List<Node>();
        foreach (var term in options?.OrderBy ?? [])
            terms.Add(new OrderTerm(new ColumnRef(schema.Columns[Known(schema, term.Column)].Name), term.Descending, NullsPlacement.Last));
        return new Select(
            NodeList.Of(schema.Columns.Select(c => (Node)new ColumnRef(c.Name))),
            new TableRef(table),
            options?.Where is { } where ? new Where(NodeList.Of([where.ToNode()])) : null,
            terms.Count == 0 ? null : new OrderBy(NodeList.Of(terms)),
            options?.Limit is { } limit ? new Limit(limit) : null,
            options?.Offset is > 0 and var offset ? new Offset(offset) : null);
    }

    private static int Known(TableSchema schema, string column) =>
        schema.IndexOf(column) is var ordinal and >= 0
            ? ordinal
            : throw new TableReadException(TableReadError.UnknownColumn, schema.Table, column,
                $"the table '{schema.Table}' has no column '{column}'; nothing was read.");

    // A NULL is null; a reader that throws (an exact decimal out of range, a stored value that does not fit the declared
    // kind) is the column's UnreadableValue. The message names the table, the column, the kind and the TYPE of the reader's
    // exception, and the exception itself is not kept as a cause: a driver's message may quote the stored value (a failed
    // decimal parse does), and a data-subject export must not leak data into a log through an exception.
    private static Func<DbDataReader, TableRow> RowMap(TableSchema schema, IReadOnlyList<TableColumnPlan> plans) =>
        reader =>
        {
            var values = new object?[plans.Count];
            for (var i = 0; i < values.Length; i++)
            {
                if (reader.IsDBNull(i)) continue;
                try { values[i] = plans[i].Read(reader, i); }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    throw new TableReadException(TableReadError.UnreadableValue, schema.Table, plans[i].Info.Name,
                        $"a stored value of column '{plans[i].Info.Name}' of table '{schema.Table}' does not fit the {plans[i].Info.Kind} kind of its column ({error.GetType().Name}).");
                }
            }
            return new TableRow(schema, values);
        };
}
