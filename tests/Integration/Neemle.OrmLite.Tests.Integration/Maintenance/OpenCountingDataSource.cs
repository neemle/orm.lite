using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// Counts the connections a maintenance call opens through a context's gated source.
internal sealed class OpenCountingDataSource(DbDataSource inner) : DbDataSource
{
    private int _opens;

    internal int Opens => Volatile.Read(ref _opens);

    public override string ConnectionString => inner.ConnectionString;

    protected override DbConnection CreateDbConnection() => throw new NotSupportedException("open asynchronously.");

    protected override async ValueTask<DbConnection> OpenDbConnectionAsync(CancellationToken cancellationToken =
        default)
    {
        Interlocked.Increment(ref _opens);
        return await inner.OpenConnectionAsync(cancellationToken);
    }
}
