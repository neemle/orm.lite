using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public sealed record CatalogColumn(string Name, string NativeType, bool Nullable, int KeyPosition);

public sealed record CatalogIndex(string Name, bool Unique, bool Partial, IReadOnlyList<string> Terms, string Definition);

public sealed record CatalogForeignKey(
    string? Name,
    IReadOnlyList<string> Columns,
    string ReferencedTable,
    IReadOnlyList<string> ReferencedColumns,
    ReferentialAction OnDelete,
    ReferentialAction OnUpdate);

public sealed record CatalogView(string Name, string? Marker);

public interface ISchemaCatalog
{
    Task<bool> TableExistsAsync(string table, CancellationToken ct = default);

    Task<CatalogView?> ViewAsync(string view, CancellationToken ct = default);

    Task<IReadOnlyList<CatalogColumn>> ColumnsAsync(string table, CancellationToken ct = default);

    Task<IReadOnlyList<CatalogIndex>> IndexesAsync(string table, CancellationToken ct = default);

    Task<IReadOnlyList<CatalogForeignKey>> ForeignKeysAsync(string table, CancellationToken ct = default);

    /// <summary>
    /// The comment the database stores for a table, or null when the table has none or does not exist
    /// (<see cref="TableExistsAsync"/> tells the two apart). A provider that has no comment store answers null, which is
    /// then the truth. A catalog written before comments existed does not implement this member, and the default
    /// refuses by name instead of answering null for a database that may be full of comments.
    /// </summary>
    Task<string?> TableCommentAsync(string table, CancellationToken ct = default) =>
        Task.FromException<string?>(WithoutCommentReads(this));

    /// <summary>
    /// The comment the database stores for a column of a table, or null when the column has none or the table or column
    /// does not exist. The same default as <see cref="TableCommentAsync"/>.
    /// </summary>
    Task<string?> ColumnCommentAsync(string table, string column, CancellationToken ct = default) =>
        Task.FromException<string?>(WithoutCommentReads(this));

    private static NotSupportedException WithoutCommentReads(ISchemaCatalog catalog) => new(
        $"{catalog.GetType().Name} does not implement TableCommentAsync and ColumnCommentAsync, so it cannot say what comment a table "
        + "or a column has; ask Capabilities.Of(Capability.ObjectComment) before reading comments through it.");
}
