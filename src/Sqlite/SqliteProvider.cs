using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteProvider(TimeSpan busyTimeout, ISqliteTriggerRegenerator? triggers = null) : ISqlProvider, ISchemaDiffProvider
{
    public const int BindParameterLimit = 32766;

    public static readonly Version MinimumVersion = new(3, 53, 3);

    public static readonly TimeSpan DefaultBusyTimeout = TimeSpan.FromSeconds(30);

    public static readonly SqliteProvider Instance = new(DefaultBusyTimeout);

    public string Id => "sqlite";

    // Only the library's own providers return a dialect, and that is what lets a statement they compile run through
    // OrmContext and UnitOfWork (ORML-378).
    private static readonly LibraryDialect Dialect = LibraryDialect.For("sqlite");

    LibraryDialect? ISqlProvider.Dialect => Dialect;

    private SqliteTableReads? _tableReads;

    ITableReads? ISqlProvider.TableReads => _tableReads ??= new SqliteTableReads(this);

    public CapabilitySet Capabilities { get; } = CapabilitySet.Everything()
        .With(Capability.ArrayParameter, Support.Emulated)
        .With(Capability.RowLock, Support.Emulated)
        .With(Capability.KeyPreservingRowLock, Support.Emulated)
        .With(Capability.IntervalArithmetic, Support.Emulated)
        .With(Capability.NamedLock, Support.Emulated)
        .With(Capability.JsonDocument, Support.Emulated)
        .With(Capability.SessionLock, Support.None)
        .With(Capability.AlterConstraint, Support.Emulated)
        .With(Capability.ObjectMarker, Support.Emulated)
        .With(Capability.RowHistoryTriggers, Support.Emulated)
        .With(Capability.CatalogGuard, Support.Emulated)
        .With(Capability.ExactDecimal, Support.Emulated)
        .With(Capability.IndexNullsOrdering, Support.None)
        .With(Capability.RowLockWait, Support.None)
        .With(Capability.MigrationTimeouts, Support.Emulated)
        .With(Capability.MaterializedView, Support.None)
        .With(Capability.Sequence, Support.None)
        .With(Capability.ObjectComment, Support.None)
        .With(Capability.StoredFunction, Support.None)
        .With(Capability.TypedJsonKeyIndex, Support.Emulated)
        .With(Capability.InvertedIndex, Support.None)
        .With(Capability.AlterColumn, Support.Emulated)
        .With(Capability.GeneratedUuid, Support.Emulated);

    // Microsoft.Data.Sqlite runs ReadUncommitted as Serializable unless the cache is shared and the transaction deferred
    // (a unit of work is neither), and ReadCommitted and RepeatableRead as Serializable; Snapshot it refuses.
    // Serializable is the one level SQLite runs as itself.
    public IReadOnlyCollection<IsolationLevel> IsolationLevels { get; } = [IsolationLevel.Serializable];

    public int MaxBindParameters => BindParameterLimit;

    private IMigrationPlanner? _planner;

    public IMigrationPlanner Planner => _planner ??= new SqliteMigrationPlanner(this);

    internal ISqliteTriggerRegenerator Triggers => triggers ?? SqliteHistoryTriggers.Instance;

    public Node Lower(Node tree) => SqliteLowering.Lower(tree);

    public ISchemaCatalog CreateCatalog(DbConnection connection, DbTransaction? transaction = null) =>
        new SqliteCatalog(this, connection, transaction);

    public TimeSpan BusyTimeout => busyTimeout;

    public ISerializer CreateSerializer() => new SqliteSerializer(MaxBindParameters);

    public void ValidateDataSource(string name, DbDataSource source)
    {
        SqliteDataSourceProbe.Require(name, source);
        if (string.IsNullOrWhiteSpace(source.ConnectionString)) return;
        var builder = new SqliteConnectionStringBuilder(source.ConnectionString);
        if (builder.DefaultTimeout <= 0)
            throw new InvalidOperationException(
                $"the sqlite data source for the {name} lane sets Default Timeout to {builder.DefaultTimeout}, "
                + "and a timeout of 0 makes SQLite wait forever on a busy database. "
                + "Set a finite number of seconds.");
    }

    public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct)
    {
        ((OrmSqliteConnection)connection).Actor = actor.Stamp;
        return Task.CompletedTask;
    }

    public Task ClearActorAsync(DbConnection connection, CancellationToken ct)
    {
        ((OrmSqliteConnection)connection).Actor = null;
        return Task.CompletedTask;
    }

    public ValueTask<ProviderTransaction> BeginTransactionAsync(
        DbConnection connection, DbDataSource source, CancellationToken ct = default) =>
        BeginTransactionAsync(connection, source, IsolationLevel.Unspecified, ct);

    public ValueTask<ProviderTransaction> BeginTransactionAsync(
        DbConnection connection, DbDataSource source, IsolationLevel level, CancellationToken ct = default) =>
        BeginAsync(connection, level, EnterWriteAsync(source, ct));

    // The transaction on a connection once the write gate is being entered: whatever releases it is what the transaction
    // gives back, and a begin that fails gives it back at once.
    private static async ValueTask<ProviderTransaction> BeginAsync(
        DbConnection connection, IsolationLevel level, ValueTask<IAsyncDisposable?> entering)
    {
        var gate = await entering;
        try
        {
            return new ProviderTransaction(((OrmSqliteConnection)connection).BeginWriteTransaction(level), gate);
        }
        catch
        {
            if (gate is not null) await gate.DisposeAsync();
            throw;
        }
    }

    // NOT async: the writer pass is recorded in the caller's own execution context, before the first await, so the flow
    // that awaits this call keeps it until the lease is disposed (and the caller must open its connection in the same
    // async method). A database without a key (private memory) has no writer gate and no pass.
    public ValueTask<IAsyncDisposable?> EnterWriteAsync(DbDataSource source, CancellationToken ct = default)
    {
        var key = SqliteDatabaseKey.Of(source);
        var pass = key is not null && source is GatedDataSource gated ? WriterPass.Begin(gated.Gate) : null;
        return Passing(SqliteWriterGate.EnterAsync(key, busyTimeout, ct), pass);
    }

    private static async ValueTask<IAsyncDisposable?> Passing(ValueTask<IAsyncDisposable?> entering, WriterPass? pass)
    {
        if (pass is null) return await entering;
        IAsyncDisposable? lease;
        try { lease = await entering; }
        catch
        {
            pass.End();
            throw;
        }
        if (lease is null)
        {
            pass.End();
            return null;
        }
        pass.Activate();
        return new PassedLease(lease, pass);
    }

    private sealed class PassedLease(IAsyncDisposable inner, WriterPass pass) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            pass.End();
            return inner.DisposeAsync();
        }
    }

    /// <summary>The key the writer gate and the database gate use: the canonical name of the first name seen for the
    /// database file (another name of one file, a hard link for instance, gives the first one's), or the shared
    /// in-memory name; null for a private database. It is fixed per data source at its first use.</summary>
    public string? DatabaseKeyOf(DbDataSource source) => SqliteDatabaseKey.Of(source);
}
