namespace Neemle.OrmLite;

public sealed partial class UnitOfWork
{
    /// <summary>
    /// Reads every column of the rows of one table named at run time inside this unit, on its connection and its transaction (no
    /// lease is taken), and so sees the unit's uncommitted rows. The arguments, the refusals and the rows are those of
    /// <see cref="OrmContext.ReadTableAsync"/>; a committed or disposed unit refuses.
    /// </summary>
    public Task<TableReadResult> ReadTableAsync(
        string table, TableReadOptions? options = null, CancellationToken ct = default) =>
        TableReader.Read(Site(), table, options, ct);

    /// <summary>
    /// The same read as a cold stream inside this unit: it borrows the unit's connection and transaction like every stream of a
    /// unit (one active stream per connection) and takes no lease. See <see cref="OrmContext.StreamTableAsync"/>.
    /// </summary>
    public QueryStream<TableRow> StreamTableAsync(
        string table, TableReadOptions? options = null, CancellationToken ct = default) =>
        TableStreamCapture.Capture(Site(), this, table, options, ct);
}
