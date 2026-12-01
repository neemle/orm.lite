using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteProvider
{
    // One migration unit with the options its migration declared. SQLite has no per-transaction lock timeout: the unit's
    // lock timeout bounds the wait for the single-writer gate and, as the connection's Default Timeout (the driver's wait
    // for a busy database, whole seconds rounded up), the wait for the write lock at BEGIN and at COMMIT, which the unit's
    // statement timeout never governs. Release puts the connection's value back and gives the gate back, so the next unit
    // of the run starts as it would have without it.
    public ValueTask<ProviderTransaction> BeginMigrationUnitAsync(
        DbConnection connection, DbDataSource source, MigrationOptions options, CancellationToken ct = default) =>
        BeginAsync(
            connection,
            IsolationLevel.Unspecified,
            UnitWait.EnterAsync(
                (OrmSqliteConnection)connection,
                SqliteWriterGate.EnterAsync(SqliteDatabaseKey.Of(source), options.LockTimeout ?? busyTimeout, ct),
                options.LockSeconds));

    // The gate of a migration unit: the single-writer gate and the connection's wait for the unit's length.
    private sealed class UnitWait : IAsyncDisposable
    {
        private readonly OrmSqliteConnection _connection;
        private readonly IAsyncDisposable? _gate;
        private readonly int _before;

        private UnitWait(OrmSqliteConnection connection, IAsyncDisposable? gate, int? seconds)
        {
            _connection = connection;
            _gate = gate;
            _before = connection.DefaultTimeout;
            if (seconds is { } wait) connection.DefaultTimeout = wait;
        }

        internal static async ValueTask<IAsyncDisposable?> EnterAsync(
            OrmSqliteConnection connection, ValueTask<IAsyncDisposable?> entering, int? seconds) =>
            new UnitWait(connection, await entering, seconds);

        public ValueTask DisposeAsync()
        {
            _connection.DefaultTimeout = _before;
            return _gate?.DisposeAsync() ?? ValueTask.CompletedTask;
        }
    }
}
