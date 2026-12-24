using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

internal sealed partial class SqliteMigrationUnit
{
    private static readonly string[] SequenceColumns =
    [
        SqliteDataLiterals.SequenceNameColumn, SqliteDataLiterals.SequenceStartColumn,
        SqliteDataLiterals.SequenceIncrementColumn, SqliteDataLiterals.SequenceLastColumn,
        SqliteDataLiterals.SequenceOwnerColumn,
    ];

    private string Owner => version ?? string.Empty;

    internal async Task<IReadOnlyList<Statement>> CreateSequenceAsync(
        SqliteCatalog catalog, CreateSequence node, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfZero(node.Increment);
        if (await HasSequenceTableAsync(catalog, ct) && await HasSequenceAsync(catalog, node.Sequence, ct))
            return node.IfNotExists
                ? []
                : throw new InvalidOperationException($"sequence '{node.Sequence}' already exists. Nothing was executed.");
        var row = new DataRow(
        [
            new StringLit(node.Sequence), new IntLit(node.Start), new IntLit(node.Increment), new NullLit(),
            new StringLit(Owner),
        ]);
        var columns = NodeList.Of(SequenceColumns.Select(c => (Node)new ColumnRef(c)));
        return Compile([EnsureSequenceTable(), new InsertData(SqliteDataLiterals.SequenceTable, columns, [row])]);
    }

    internal async Task<IReadOnlyList<Statement>> DropSequenceAsync(
        SqliteCatalog catalog, DropSequence node, CancellationToken ct)
    {
        var table = await HasSequenceTableAsync(catalog, ct);
        if (node.OnlyIfCreated)
            return table ? [Compile(Forget(new And(Named(node.Sequence), OwnedByThisMigration())))] : [];
        if (table && await HasSequenceAsync(catalog, node.Sequence, ct)) return [Compile(Forget(Named(node.Sequence)))];
        return node.IfExists ? [] : throw new UnknownSequenceException(provider.Id, node.Sequence);
    }

    private static Node EnsureSequenceTable() =>
        new CreateTable(SqliteDataLiterals.SequenceTable,
        [
            new ColumnDef(SqliteDataLiterals.SequenceNameColumn, new TypeRef(ColumnType.Text), false, true),
            new ColumnDef(SqliteDataLiterals.SequenceStartColumn, new TypeRef(ColumnType.Int64), false),
            new ColumnDef(SqliteDataLiterals.SequenceIncrementColumn, new TypeRef(ColumnType.Int64), false),
            new ColumnDef(SqliteDataLiterals.SequenceLastColumn, new TypeRef(ColumnType.Int64)),
            new ColumnDef(SqliteDataLiterals.SequenceOwnerColumn, new TypeRef(ColumnType.Text), false),
        ]);

    private static Node Named(string sequence) => new Compare(
        CompareOp.Equal, new ColumnRef(SqliteDataLiterals.SequenceNameColumn), new StringLit(sequence));

    private Node OwnedByThisMigration() => new Compare(
        CompareOp.Equal, new ColumnRef(SqliteDataLiterals.SequenceOwnerColumn), new StringLit(Owner));

    private static Node Forget(Node which) => new DeleteDataWhere(SqliteDataLiterals.SequenceTable, which);

    private async Task<bool> HasSequenceTableAsync(SqliteCatalog catalog, CancellationToken ct)
    {
        if (!await catalog.TableExistsAsync(SqliteDataLiterals.SequenceTable, ct)) return false;
        var columns = await catalog.TableColumnsAsync(SqliteDataLiterals.SequenceTable, ct);
        return columns.Select(c => c.Name).SequenceEqual(SequenceColumns, StringComparer.OrdinalIgnoreCase)
            ? true
            : throw new InvalidOperationException(
                $"table '{SqliteDataLiterals.SequenceTable}' exists and its columns are not those of the library's "
                + "sequence table; rename that table. Nothing was executed.");
    }

    private static async Task<bool> HasSequenceAsync(SqliteCatalog catalog, string sequence, CancellationToken ct)
    {
        var query = new Select(
            [new ColumnRef(SqliteDataLiterals.SequenceNameColumn)],
            new TableRef(SqliteDataLiterals.SequenceTable),
            new Where([Named(sequence)]));
        return (await catalog.RowsAsync(query, ct)).Count > 0;
    }
}
