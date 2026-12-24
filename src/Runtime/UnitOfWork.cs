#nullable enable
using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public sealed partial class UnitOfWork : IAsyncDisposable
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DbConnection, object> s_open = new();

    private readonly DbConnection _connection;
    private readonly DbTransaction _transaction;
    private readonly ISqlProvider _provider;
    private IAsyncDisposable? _release;
    private readonly TransactionTrace? _trace;
    internal PolicyLifetime PolicyLifetime { get; } = new();

    private bool _committed;
    private bool _disposed;

    private UnitOfWork(DbConnection connection, ProviderTransaction started, ISqlProvider provider, TransactionTrace?
            trace)
    {
        _trace = trace;
        _connection = connection;
        _transaction = started.Transaction;
        _release = started.Release;
        _provider = provider;
        ConstraintViolations.BindConnection(connection, provider);
    }

    public static Task<UnitOfWork> BeginAsync(OrmContext context, CancellationToken ct = default) =>
        BeginCoreAsync(context, ct, false);

    // Begins with the isolation level the caller chose; the driver receives the level as it is. A level the provider
    // does not run natively is refused with CapabilityNotSupportedException before any connection opens.
    [RequiresCapability(Capability.TransactionIsolation)]
    public static Task<UnitOfWork> BeginAsync(OrmContext context, IsolationLevel level, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.RequirePrimary(nameof(UnitOfWork));
        IsolationSupport.Require(context.Provider, level);
        return BeginCoreAsync(context, ct, false, level);
    }

    internal static Task<UnitOfWork> BeginGraphSaveAsync(OrmContext context, CancellationToken ct) =>
        BeginCoreAsync(context, ct, true);

    private static async Task<UnitOfWork> BeginCoreAsync(OrmContext context, CancellationToken ct, bool graphSave,
        IsolationLevel? level = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.RequirePrimary(nameof(UnitOfWork));
        var connection = graphSave ? await GraphSaveOpen.ConnectionAsync(context, ct)
            : await context.DataSource.OpenConnectionAsync(ct);
        var acquired = new GraphSaveAcquire(connection, () => s_open.Remove(connection));
        try
        {
            var started = level is { } chosen
                ? await context.Provider.BeginTransactionAsync(connection, context.DataSource, chosen, ct)
                : await context.Provider.BeginTransactionAsync(connection, context.DataSource, ct);
            acquired.Started = started;
            s_open.AddOrUpdate(connection, started);
            acquired.Trace = TransactionTrace.Begin(connection);
            var unit = new UnitOfWork(connection, started, context.Provider, acquired.Trace);
            acquired.Unit = unit;
            PolicyOrigins.Record(connection, context, unit);
            return unit;
        }
        catch (Exception primary) { await acquired.FailedAsync(primary); throw; }
    }

    public DbConnection Connection
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _connection;
        }
    }

    public DbTransaction Transaction
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _transaction;
        }
    }

    public bool Committed => _committed;

    internal static UnitOfWork AttachOrphan(OrphanUnitAcquire acquired)
    {
        var connection = acquired.Connection!;
        var started = acquired.Started!.Value;
        acquired.Trace = TransactionTrace.Begin(connection);
        var unit = new UnitOfWork(connection, started, acquired.Operation.Provider, acquired.Trace);
        acquired.Unit = unit;
        s_open.Add(connection, started);
        PolicyOrigins.Record(connection, acquired.Operation.Context, unit);
        return unit;
    }

    internal ISqlProvider Provider => _provider;

    internal static bool IsOpenOn(DbConnection connection) => s_open.TryGetValue(connection, out _);

    internal static DbTransaction? TransactionOn(DbConnection connection) =>
        s_open.TryGetValue(connection, out var started) ? ((ProviderTransaction)started).Transaction : null;

    [RequiresCapability(Capability.NamedLock)]
    public Task LockAsync(string key) => LockCoreAsync(NamedLockKind.Exclusive, key);

    [RequiresCapability(Capability.NamedLock)]
    public Task LockSharedAsync(string key) => LockCoreAsync(NamedLockKind.Shared, key);

    private async Task LockCoreAsync(NamedLockKind kind, string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var statement = StatementCompiler.Compile(
            new Select([new NamedLock(kind, new Param(0, key, "k"))]), _provider, StatementKind.Write);
        await using var cmd = _connection.CreateCommand();
        cmd.Transaction = _transaction;
        cmd.CommandText = statement.Text;
        cmd.BindClassifier(statement);
        foreach (var parameter in statement.Parameters)
            cmd.AddParam(parameter.Name, parameter.Value);
        await cmd.RunNonQueryAsync(statement.Kind);
    }

    public async Task CommitAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_committed)
            throw new InvalidOperationException(
                "this unit of work has already been committed; a second commit would silently succeed "
                + "against a transaction that no longer exists and hide a double-run of the composition.");
        // Before anything is closed or committed: a transaction the server aborted keeps nothing, and a commit of it
        // would report a success (ORML-419). Nothing is committed on a refusal and the unit is still disposable.
        await _provider.EnsureCommittableAsync(_connection, _transaction, default);
        await PolicyLifetime.CloseAsync();
        await _transaction.CommitAsync();
        _committed = true;
        _trace?.Commit();
        await ReleaseAsync();
    }

    private async ValueTask ReleaseAsync()
    {
        var release = Interlocked.Exchange(ref _release, null);
        if (release is not null) await release.DisposeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        var cleanup = new PolicyCleanupSteps();
        await cleanup.RunAsync(PolicyLifetime.CloseAsync);
        cleanup.Run(() => _trace?.Dispose());
        cleanup.Run(() => s_open.Remove(_connection));
        await cleanup.RunAsync(() => _transaction.DisposeAsync().AsTask());
        cleanup.Run(() => ConstraintViolations.UnbindConnection(_connection));
        await cleanup.RunAsync(() => _connection.DisposeAsync().AsTask());
        await cleanup.RunAsync(() => ReleaseAsync().AsTask());
        cleanup.ThrowIfFailed();
    }

}
