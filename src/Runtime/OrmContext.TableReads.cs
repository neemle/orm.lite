namespace Neemle.OrmLite;

public sealed partial class OrmContext
{
    /// <summary>
    /// Reads every column of the rows of one table named at run time, with no entity class, and returns them as
    /// <see cref="TableRow"/>s: the columns in the order of the database's catalogue and a value of the provider's documented
    /// CLR type for each (an exact decimal, a <see cref="Jsonb"/> document, a UTC moment, NULL as null; see the value map in
    /// providers.md). The table is the table as stored: no soft-delete, visibility, mask or redaction of an entity registered
    /// for it applies, so the host owns which tables it reads. The name is one unqualified table name; an invalid name, the
    /// library's own tables and the objects of the engine are refused as arguments before any connection, and an absent name,
    /// a view, an unknown column of <paramref name="options"/> and a column of a type the read does not map are refused by name
    /// with a <see cref="TableReadException"/> before the data statement runs. One connection does the whole call, so the
    /// catalogue and the rows are read under one lease. The rows are buffered: give a <see cref="TableReadOptions.Limit"/> or
    /// use <see cref="StreamTableAsync"/> for a table that may be large. Allowed on a context from <see cref="ForReads"/>.
    /// </summary>
    public Task<TableReadResult> ReadTableAsync(
        string table, TableReadOptions? options = null, CancellationToken ct = default) =>
        TableReader.Read(Site(), table, options, ct);

    /// <summary>
    /// The same read as a cold stream of rows: nothing is opened until the first advance, which leases one connection, reads the
    /// catalogue and starts the one data statement; one row is read per advance with no read-ahead, and the lease is returned
    /// exactly once on every ending. The arguments are refused here, as for <see cref="ReadTableAsync"/>; what the catalogue
    /// refuses is raised at the first advance as a <see cref="QueryStreamException"/> with <see cref="QueryStreamError.InvalidRequest"/>
    /// and the <see cref="TableReadException"/> as its cause. Each enumeration plans afresh. The token ends the stream as for
    /// every <see cref="QueryStream{T}"/>.
    /// </summary>
    public QueryStream<TableRow> StreamTableAsync(
        string table, TableReadOptions? options = null, CancellationToken ct = default) =>
        TableStreamCapture.Capture(Site(), null, table, options, ct);
}
