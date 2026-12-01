#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public sealed partial class UnitOfWork
{
    // The unit's own connection and transaction; refused once the unit is disposed or committed.
    private StatementSite Site()
    {
        var connection = Connection;
        if (_committed)
            throw new InvalidOperationException(
                "this unit of work has already been committed; run the statement on a new unit or on the context.");
        return new StatementSite(_provider, _dataSource, connection, _transaction, false);
    }

    /// <summary>
    /// Runs a typed statement that writes inside this unit, on its connection and its transaction, and returns the number
    /// of rows it affected. The rows are undone when the unit is disposed without a commit. A statement that cancels while
    /// it runs can leave the transaction unusable on some drivers, so roll the unit back when it does. The refusals are
    /// those of <see cref="OrmContext.ExecuteAsync(Node, CancellationToken)"/>, and a committed or disposed unit refuses.
    /// </summary>
    public Task<int> ExecuteAsync(Node statement, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return TypedStatements.ExecuteAsync(Site(), statement, ct);
    }

    /// <summary>Runs a statement the library compiled for this unit's provider and that writes, inside this unit.</summary>
    public Task<int> ExecuteAsync(Statement statement, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return TypedStatements.ExecuteAsync(Site(), statement, ct);
    }

    /// <summary>Runs a typed statement inside this unit and returns its first value as <typeparamref name="T"/>.</summary>
    public Task<T> ScalarAsync<T>(Node statement, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return TypedStatements.ScalarAsync<T>(Site(), statement, ct);
    }

    /// <summary>Runs a statement the library compiled for this unit's provider and returns its first value as <typeparamref name="T"/>.</summary>
    public Task<T> ScalarAsync<T>(Statement statement, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return TypedStatements.ScalarAsync<T>(Site(), statement, ct);
    }

    /// <summary>Runs a typed statement inside this unit and maps every row it returns with <paramref name="map"/>.</summary>
    public Task<List<TRow>> RowsAsync<TRow>(Node statement, Func<DbDataReader, TRow> map, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return TypedStatements.RowsAsync(Site(), statement, map, ct);
    }

    /// <summary>Runs a statement the library compiled for this unit's provider and maps every row it returns.</summary>
    public Task<List<TRow>> RowsAsync<TRow>(Statement statement, Func<DbDataReader, TRow> map, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return TypedStatements.RowsAsync(Site(), statement, map, ct);
    }
}
