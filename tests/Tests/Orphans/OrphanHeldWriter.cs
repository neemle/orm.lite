using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Orphans;

// ORML-152: a session with an open transaction in a named database. With write it has run an UPDATE of that database's
// harness_writer row, so it holds a transaction id (pg_stat_activity.backend_xid); without write it has only begun, so it
// holds none and a precondition built on the id must fail on it. Disposal rolls the transaction back.
internal sealed class OrphanHeldWriter : IAsyncDisposable
{
    internal const string Table = "harness_writer";

    private readonly NpgsqlConnection _connection;
    private NpgsqlTransaction? _transaction;

    private OrphanHeldWriter(NpgsqlConnection connection, NpgsqlTransaction transaction, string database, int pid)
    {
        (_connection, _transaction, Database, Pid) = (connection, transaction, database, pid);
    }

    internal string Database { get; }
    internal int Pid { get; }

    internal static async Task<OrphanHeldWriter> OpenAsync(string server, string database, bool write)
    {
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server)
            { Database = database, Pooling = false }.ConnectionString);
        try
        {
            await connection.OpenAsync();
            var transaction = await connection.BeginTransactionAsync();
            var writer = new OrphanHeldWriter(connection, transaction, database,
                Convert.ToInt32(await Scalar(connection, transaction, "SELECT pg_catalog.pg_backend_pid()")));
            if (write)
                Assert.Equal(1, await Execute(connection, transaction,
                    "UPDATE " + Table + " SET n=n+1 WHERE id=1"));
            return writer;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    // PREPARE TRANSACTION: the transaction survives this session as a prepared transaction of its database, with no
    // backend and so no pg_stat_activity row. The caller ends it with OrphanSessionHarness.RollbackPreparedAsync.
    internal async Task PrepareAsync(string gid)
    {
        await Execute(_connection, _transaction!, "PREPARE TRANSACTION '" + gid.Replace("'", "''") + "'");
        _transaction = null;
    }

    // The value of the row as this session sees it, inside its own still-open transaction.
    internal async Task<int> OwnValueAsync() =>
        Convert.ToInt32(await Scalar(_connection, _transaction!, "SELECT n FROM " + Table + " WHERE id=1"));

    private static async Task<object?> Scalar(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return await command.ExecuteScalarAsync();
    }

    private static async Task<int> Execute(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return await command.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_transaction is not null) await _transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception error) when (error is NpgsqlException or InvalidOperationException or ObjectDisposedException)
        {
            // The server may already have ended the session (a database dropped WITH (FORCE)); nothing is left to undo.
        }
        finally
        {
            _transaction = null;
            await _connection.DisposeAsync();
        }
    }
}
