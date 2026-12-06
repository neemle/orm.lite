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

public enum CatalogConstraintKind
{
    PrimaryKey,
    ForeignKey,
    Unique,
    Check,

    // PostgreSQL only; appended so the earlier values keep their numbers.
    Exclusion,
    ConstraintTrigger,

    // PostgreSQL 18 and later keep a NOT NULL as a constraint row of its own.
    NotNull,
}

public sealed record CatalogConstraint(string Name, CatalogConstraintKind Kind);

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

    /// <summary>
    /// The constraint named <paramref name="name"/> on <paramref name="table"/> (a primary key, foreign key, unique or check
    /// constraint; PostgreSQL also reports an exclusion, a constraint trigger and, from version 18, a NOT NULL), or null
    /// when the table has no such constraint or the table does not exist. Only the name decides
    /// the match, never the definition. A catalog written before this lookup
    /// existed does not implement it, and the default refuses by name instead of answering null, which would make a guarded
    /// constraint operation add or drop what it should have found. A catalog that wraps another one must forward the call.
    /// </summary>
    Task<CatalogConstraint?> ConstraintAsync(string table, string name, CancellationToken ct = default) =>
        Task.FromException<CatalogConstraint?>(new NotSupportedException(
            $"{GetType().Name} does not implement ConstraintAsync, so it cannot say whether a table has a constraint of a name; "
            + "a guarded constraint operation is decided by that lookup."));

    private static NotSupportedException WithoutCommentReads(ISchemaCatalog catalog) => new(
        $"{catalog.GetType().Name} does not implement TableCommentAsync and ColumnCommentAsync, so it cannot say what comment a table "
        + "or a column has; implement both, or forward both to the catalog it wraps (a provider without the "
        + "ObjectComment capability stores no comment and answers null).");
}
