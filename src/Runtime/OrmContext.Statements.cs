#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public sealed partial class OrmContext
{
    private StatementSite Site() => new(Provider, DataSource, null, null, ReadsOnly);

    /// <summary>
    /// Runs a typed statement that writes (an insert, an update, a delete, or a data insert or delete of the migration
    /// builder) and returns the number of rows it affected. The statement runs as written on this context's own
    /// connection under the current <see cref="DbLane"/>; the diagnostics, parameter redaction, constraint translation
    /// and cancellation are those of every statement the library runs. A statement that is not a data statement, a tree
    /// with a node that is not a data node of the library (a node of another assembly, a schema or session-lock node,
    /// text) or a name that is not plain, and a write on a context from <see cref="ForReads"/> are refused with no
    /// connection opened, and a capability the provider lacks raises <see cref="CapabilityNotSupportedException"/> before
    /// the command is made.
    /// </summary>
    public Task<int> ExecuteAsync(Node statement, CancellationToken ct = default) =>
        TypedStatements.ExecuteAsync(Site(), statement, ct);

    /// <summary>
    /// Runs a statement the library compiled for this provider and that writes. A <see cref="Statement"/> built by hand,
    /// edited with <c>with</c>, compiled from a tree that is refused as above or compiled for another provider is refused.
    /// </summary>
    public Task<int> ExecuteAsync(Statement statement, CancellationToken ct = default) =>
        TypedStatements.ExecuteAsync(Site(), statement, ct);

    /// <summary>
    /// Runs a typed statement and returns its first column of its first row converted to <typeparamref name="T"/>; a
    /// stored NULL and no row both give <c>default</c>. A write is accepted here when it returns a row.
    /// </summary>
    public Task<T> ScalarAsync<T>(Node statement, CancellationToken ct = default) =>
        TypedStatements.ScalarAsync<T>(Site(), statement, ct);

    /// <summary>Runs a statement the library compiled for this provider and returns its first value as <typeparamref name="T"/>.</summary>
    public Task<T> ScalarAsync<T>(Statement statement, CancellationToken ct = default) =>
        TypedStatements.ScalarAsync<T>(Site(), statement, ct);

    /// <summary>
    /// Runs a typed statement and maps every row it returns with <paramref name="map"/>. A write is accepted here when it
    /// returns rows.
    /// </summary>
    public Task<List<TRow>> RowsAsync<TRow>(Node statement, Func<DbDataReader, TRow> map, CancellationToken ct = default) =>
        TypedStatements.RowsAsync(Site(), statement, map, ct);

    /// <summary>Runs a statement the library compiled for this provider and maps every row it returns.</summary>
    public Task<List<TRow>> RowsAsync<TRow>(Statement statement, Func<DbDataReader, TRow> map, CancellationToken ct = default) =>
        TypedStatements.RowsAsync(Site(), statement, map, ct);
}
