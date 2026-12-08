using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public readonly record struct ProviderTransaction(DbTransaction Transaction, IAsyncDisposable? Release);

public interface ISqlProvider
{
    string Id { get; }

    // The dialect of the library's own provider this is (PostgresProvider and SqliteProvider each return theirs), null for
    // every provider written elsewhere. It is the only thing that lets StatementCompiler.Compile stamp a Statement as
    // runnable (ORML-378). It is internal, so a provider in a consumer's assembly cannot return one, whatever Id it
    // reports. The assemblies that can return one are the ones the Runtime grants InternalsVisibleTo, each by the public
    // key of the library: the library's Sqlite and Postgres providers and its Tests assembly (the key is public, so the
    // grant keeps out an assembly that is only named like a friend, not one signed with the key on purpose).
    internal LibraryDialect? Dialect => null;

    // The facts a whole-row read of a table named at run time takes from the provider (ORML-291). Like Dialect it is internal and
    // only the library's own providers return one; null means the provider does not read a table by name.
    internal ITableReads? TableReads => null;

    // Asked by UnitOfWork.CommitAsync before it commits: throws TransactionAbortedException when the server has already
    // aborted the unit's transaction (PostgreSQL after a failed or cancelled statement), so a commit that would keep
    // nothing is refused by name instead of reporting success (ORML-419). The default asks nothing and costs nothing: a
    // provider whose transaction survives a failed statement (SQLite) and every provider written elsewhere keep committing.
    internal ValueTask EnsureCommittableAsync(DbConnection connection, DbTransaction transaction, CancellationToken ct) =>
        ValueTask.CompletedTask;

    CapabilitySet Capabilities { get; }

    ISerializer CreateSerializer();

    Node Lower(Node tree) => tree;

    IMigrationPlanner? Planner => null;

    ISchemaCatalog CreateCatalog(DbConnection connection, DbTransaction? transaction = null) =>
        throw new NotSupportedException($"provider '{Id}' offers no schema catalog.");

    int MaxBindParameters => 32766;

    /// <summary>
    /// The <see cref="ConstraintViolationException"/> for a driver exception that reports a broken unique, foreign key,
    /// check or not-null constraint, built from the driver's documented error contract and never from message text, or
    /// null when <paramref name="error"/> is not one (another driver's exception, or another kind of failure). A
    /// provider that does not implement it classifies nothing, so its drivers' exceptions stay as they are.
    /// </summary>
    ConstraintViolationException? ClassifyConstraintViolation(DbException error) => null;

    void ValidateDataSource(string name, DbDataSource source)
    {
    }

    Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
        throw new NotSupportedException($"provider '{Id}' does not stamp the acting user on a connection.");

    Task ClearActorAsync(DbConnection connection, CancellationToken ct) => Task.CompletedTask;

    async ValueTask<ProviderTransaction> BeginTransactionAsync(
        DbConnection connection, DbDataSource source, CancellationToken ct = default) =>
        new(await connection.BeginTransactionAsync(ct), null);

    // The isolation levels the provider runs as themselves. UnitOfWork.BeginAsync(context, level) refuses any other
    // level before a connection opens; a provider that does not override this leaves every level to its driver.
    IReadOnlyCollection<IsolationLevel> IsolationLevels =>
    [
        IsolationLevel.ReadUncommitted, IsolationLevel.ReadCommitted, IsolationLevel.RepeatableRead,
        IsolationLevel.Serializable, IsolationLevel.Snapshot,
    ];

    // Begins with an isolation level the caller chose. UnitOfWork has already refused a level the provider does not
    // run as itself (Capability.TransactionIsolation and IsolationLevels), so this passes the level to the driver.
    async ValueTask<ProviderTransaction> BeginTransactionAsync(
        DbConnection connection, DbDataSource source, IsolationLevel level, CancellationToken ct = default) =>
        new(await connection.BeginTransactionAsync(level, ct), null);

    // Begins the transaction of one migration unit with the options its migration declared in force, and returns the
    // means of putting back whatever the provider changed on the connection (ProviderTransaction.Release). The runner
    // calls this only for a unit that declares options, and only after it has refused a provider that states
    // Capability.MigrationTimeouts as None; a provider that states a level and does not implement this refuses by name.
    ValueTask<ProviderTransaction> BeginMigrationUnitAsync(
        DbConnection connection, DbDataSource source, MigrationOptions options, CancellationToken ct = default) =>
        throw new CapabilityNotSupportedException(Id, nameof(MigrationOptions), Capability.MigrationTimeouts);

    // Enters the provider's writer gate, if it has one, and returns what leaves it (null when there is none). Take a
    // connection first where you can: a flow that takes the writer gate and then leases a connection is let through a raised
    // database gate (an exclusive scope's acquisition) only until the scope is granted, and only the flow that called this
    // member. Call it from the method that then opens the connection, and await it there: do not put an async helper between
    // the two, because the pass a provider records for the caller lives in the context of the method that called it.
    ValueTask<IAsyncDisposable?> EnterWriteAsync(DbDataSource source, CancellationToken ct = default) =>
        ValueTask.FromResult<IAsyncDisposable?>(null);

    // The statement that recomputes the stored rows of a materialized view. A provider without materialized views keeps
    // this default and refuses by name, before any connection is opened.
    Statement RefreshMaterializedView(string view) =>
        throw new CapabilityNotSupportedException(Id, nameof(RefreshMaterializedView),
            Capability.MaterializedView, view);

    // The identity of the database a lane's data source reaches, used only as the in-process key under which every
    // GatedDataSource of that database shares one gate (exclusive maintenance waits for, and holds back, all of them).
    // It is never printed. Null means the database cannot be identified, so the gate is private to the one
    // GatedDataSource: it excludes nobody else.
    string? DatabaseKeyOf(DbDataSource source) => null;
}
