#nullable enable
using System;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;

namespace Neemle.OrmLite;

public sealed class GatedDataSource(ISqlProvider provider, DbDataSource request, DbDataSource background,
    DbDataSource ops) : DbDataSource
{
    private static readonly ConditionalWeakTable<DbConnection, Lease> s_leases = new();

    private readonly ISqlProvider _provider = provider ?? throw new ArgumentNullException(nameof(provider));
    private OrmDiagnostics _diagnostics = OrmDiagnostics.Disabled(provider);
    private readonly DbDataSource _request = Checked(provider, request, nameof(request));
    private readonly DbDataSource _background = Checked(provider, background, nameof(background));
    private readonly DbDataSource _ops = Checked(provider, ops, nameof(ops));

    internal GatedDataSource(ISqlProvider provider, DbDataSource request, DbDataSource background, DbDataSource ops,
            OrmDiagnostics diagnostics)
        : this(provider, request, background, ops) => _diagnostics = diagnostics;

    public ISqlProvider Provider => _provider;

    // Set on the data source of a ForReads() context (the read replica): the migration runner refuses it before any
    // connection opens.
    internal bool ReadsOnly { get; init; }

    // How OrmLite.OpenAsync limits each lane (the admission queue in front of its pool); null for a data source built by
    // hand, which limits nothing.
    internal AdmissionPlan? AdmissionPlan { get; init; }

    private readonly LaneAdmission _requestAdmission = new();
    private readonly LaneAdmission _backgroundAdmission = new();

    // The queue in front of the lane's pool, resolved once per lane and kept (never per lease). The Ops lane is never
    // admitted.
    private Admission? AdmissionOf(DbLaneKind lane) => lane switch
    {
        DbLaneKind.Request => _requestAdmission.Get(this, lane),
        DbLaneKind.Background => _backgroundAdmission.Get(this, lane),
        _ => null,
    };

    // (1) a limit the operator set for the lane: a queue of its own for that lane of this data source, replacing the
    // default for that lane only; (2) otherwise no default means no queue; (3) a default that is one limit for the whole
    // database: the database's queue, on the gate; (4) otherwise the queue of the lane's pool, on the gate, one per source
    // instance (lanes and contexts handed the same source share it).
    private Admission? Resolve(DbLaneKind lane)
    {
        if (AdmissionPlan is not { } plan) return null;
        if (plan.Explicit(lane) is { } explicitLimit) return new Admission(explicitLimit);
        if (plan.Default(lane) is not { } limit) return null;
        return plan.PerDatabase ? Gate.SharedAdmission(limit) : Gate.AdmissionOf(LaneSource(lane), limit);
    }

    private sealed class LaneAdmission
    {
        private volatile bool _resolved;
        private Admission? _admission;

        internal Admission? Get(GatedDataSource owner, DbLaneKind lane)
        {
            if (_resolved) return _admission;
            lock (this)
            {
                if (!_resolved)
                {
                    _admission = owner.Resolve(lane);
                    _resolved = true;
                }
            }
            return _admission;
        }
    }

    // The data source of the exclusive scope's own connection, when the provider's factory supplied one (a PostgreSQL
    // session whose end is the scope's end); null means the scope uses the Ops lane. Validated like a lane.
    private readonly DbDataSource? _exclusive;

    internal DbDataSource? ExclusiveSource
    {
        get => _exclusive;
        init
        {
            if (value is not null) _provider.ValidateDataSource(nameof(ExclusiveSource), value);
            _exclusive = value;
        }
    }

    public override string ConnectionString => _background.ConnectionString;

    private static DbDataSource Checked(ISqlProvider? provider, DbDataSource? source, string name)
    {
        if (provider is null) throw new ArgumentNullException(nameof(provider));
        if (source is null) throw new ArgumentNullException(name);
        provider.ValidateDataSource(name, source);
        return source;
    }

    private DbDataSource LaneSource(DbLaneKind lane) => lane switch
    {
        DbLaneKind.Request => _request,
        DbLaneKind.Background => _background,
        DbLaneKind.Ops => _ops,
        _ => throw new ArgumentOutOfRangeException(nameof(lane), lane, "GatedDataSource has no pool for this lane."),
    };

    // The database's gate, shared by every GatedDataSource of that database. The key is computed once, at first use
    // and from the Background lane's source (the one whose connection string this data source exposes), never in the
    // constructor.
    private DatabaseGate? _gate;

    // A read of an initialised gate allocates nothing (no closure over this). Two racing first readers get one gate:
    // for a key both reach the same registry entry, for a null key the loser's private gate is dropped unused.
    internal DatabaseGate Gate => Volatile.Read(ref _gate) ?? CreateGate();

    private DatabaseGate CreateGate() =>
        Interlocked.CompareExchange(ref _gate, DatabaseGate.For(RegistryKey()), null) ?? _gate!;

    // The registry key: the provider's id and its key, joined so that no two (id, key) pairs can give one string (the id
    // is length-prefixed). A provider whose key is null stays private to this data source.
    private string? RegistryKey() =>
        _provider.DatabaseKeyOf(_background) is { } key ? _provider.Id.Length + ":" + _provider.Id + ":" + key : null;

    // The one place a connection becomes a lease. A caller that takes part in the gate enters it BEFORE the connection
    // opens (so one that waits holds no pooled connection) and the lease frees its ticket in the exchange that releases
    // it; a failed open frees it here. The still-current prior lease of the same connection gives up its ticket only when
    // that connection is closed, since nothing will ever close it then; one that is still open stays as it is, with its
    // ticket and its state handler, for its reader (the driver refuses the re-open, and the original reader must stay
    // counted until it closes). The exclusive scope's own connection does not enter the gate (it is the one that
    // raises it).
    private async ValueTask OpenLeasedAsync(DbConnection inner, bool entersGate, DbLaneKind lane, CancellationToken ct)
    {
        if (s_leases.TryGetValue(inner, out var prior) && inner.State == ConnectionState.Closed)
        {
            inner.StateChange -= prior.OnStateChange;
            s_leases.Remove(inner);
            prior.ReleaseTicket();
        }

        var gate = entersGate ? Gate : null;
        var ticket = gate is null ? null : await gate.EnterAsync(ct);
        try
        {
            // The queue in front of the pool comes after the gate and before the open, and its slot rides the ticket,
            // so every path that frees the ticket returns the slot. A caller that cancels while it waits falls into the
            // catch below and gives its ticket back. A flow that holds the database's writer gate (an active writer
            // pass) is not queued: another flow may hold the only slot while it waits for that very gate, and the two
            // would wait for each other. It counts as active, so nobody else is admitted past the limit meanwhile.
            if (ticket is not null && AdmissionOf(lane) is { } admission)
                ticket.Attach(await admission.EnterAsync(WriterPass.Holds(gate!), ct));
            await inner.OpenAsync(ct);
            var lease = new Lease(DbLane.CurrentScope, _diagnostics, this, ticket);
            lease.Acquire();
            s_leases.Add(inner, lease);
            inner.StateChange += lease.OnStateChange;
        }
        catch
        {
            ticket?.Release();
            throw;
        }
    }

    private async ValueTask<DbConnection> LeaseAsync(DbConnection inner, bool entersGate, DbLaneKind lane,
        CancellationToken ct)
    {
        await OpenLeasedAsync(inner, entersGate, lane, ct);
        try
        {
            await (DbActor.Current is { } actor
                ? _provider.StampActorAsync(inner, actor, ct)
                : _provider.ClearActorAsync(inner, ct));
        }
        catch
        {
            // Closing frees the ticket with the lease; the explicit release is for a close that raises no state change.
            LeaseOf(inner)?.ReleaseTicket();
            await inner.CloseAsync();
            throw;
        }
        return inner;
    }

    protected override ValueTask<DbConnection> OpenDbConnectionAsync(CancellationToken cancellationToken = default)
    {
        var lane = DbLane.Current;
        return OpenLeasedConnectionAsync(true, lane, LaneSource(lane), cancellationToken);
    }

    // The exclusive scope's own connection: a lease like any other (so its commands are diagnosed), opened without
    // entering the gate that its owner is about to raise, from the exclusive data source when there is one (closing it
    // ends the session) and otherwise from the lane of the caller.
    // The open runs with the ambient System.Transactions transaction suppressed, as AdvisorySessionLocks.TryLeaseAsync's does:
    // a connection that enlists in the caller's transaction keeps its session, and with it the advisory lock, until that
    // transaction ends, whatever the scope's disposal does.
    internal async ValueTask<DbConnection> OpenExclusiveConnectionAsync(CancellationToken ct)
    {
        DbConnection connection;
        using (new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled))
            connection = await OpenLeasedConnectionAsync(false, DbLane.Current, _exclusive ?? LaneSource(DbLane.Current), ct);
        return connection;
    }

    private async ValueTask<DbConnection> OpenLeasedConnectionAsync(
        bool entersGate, DbLaneKind lane, DbDataSource source, CancellationToken ct)
    {
        var connection = source.CreateConnection();
        try
        {
            return await LeaseAsync(connection, entersGate, lane, ct);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    internal async Task<DbConnection> OpenMetadataConnectionAsync(CancellationToken ct)
    {
        var lane = DbLane.Current;
        var connection = LaneSource(lane).CreateConnection();
        try
        {
            await OpenLeasedAsync(connection, true, lane, ct);
            return connection;
        }
        catch (Exception primary)
        {
            var errors = new List<Exception>();
            try { await connection.DisposeAsync(); }
            catch (Exception cleanup) { errors.Add(cleanup); }
            if (primary is OperationCanceledException && ct.IsCancellationRequested)
                throw new SchemaDiffCanceledException(primary, ct, errors);
            throw new SchemaDiffException(SchemaDiffError.ProviderFailure, primary, errors);
        }
    }

    internal async ValueTask<DbConnection> OpenStreamConnectionAsync(CancellationToken ct)
    {
        var lane = DbLane.Current;
        var connection = LaneSource(lane).CreateConnection();
        try { return await StreamLeaseAsync(connection, lane, ct); }
        catch (Exception primary)
        {
            var cleanup = new StreamCleanup();
            await cleanup.Attempt(() => new ValueTask(connection.CloseAsync()));
            var disposed = await cleanup.Attempt(connection.DisposeAsync);
            if (disposed) LeaseOf(connection)?.ReleaseStream();
            throw new StreamOpenFailure(primary, cleanup.Errors);
        }
    }

    internal ValueTask<DbConnection> OpenGraphSaveConnectionAsync(CancellationToken ct)
    {
        var lane = DbLane.Current;
        return GraphSaveOpen.LeaseAsync(LaneSource(lane).CreateConnection(),
            connection => StreamLeaseAsync(connection, lane, ct));
    }

    private async ValueTask<DbConnection> StreamLeaseAsync(DbConnection inner, DbLaneKind lane, CancellationToken ct)
    {
        await OpenLeasedAsync(inner, true, lane, ct);
        try
        {
            await (DbActor.Current is { } actor
                ? _provider.StampActorAsync(inner, actor, ct) : _provider.ClearActorAsync(inner, ct));
        }
        catch
        {
            // The caller's close and dispose frees the ticket with the lease; a dispose that fails must not leave the
            // gate waiting for it, and releasing a ticket twice counts once.
            LeaseOf(inner)?.ReleaseTicket();
            throw;
        }
        return inner;
    }

    // The lane is read here, where the connection's source is picked, and travels with the command: the lease is admitted
    // on the pool the connection came from, whatever lane scope the command is executed under.
    protected override DbCommand CreateDbCommand(string? commandText = null)
    {
        var lane = DbLane.Current;
        return new GatedCommand(this, lane, LaneSource(lane).CreateConnection(), commandText);
    }

    protected override DbConnection CreateDbConnection() =>
        throw Refused("CreateConnection", "OpenConnectionAsync");

    protected override DbConnection OpenDbConnection() =>
        throw Refused("OpenConnection", "OpenConnectionAsync");

    protected override DbBatch CreateDbBatch() =>
        throw Refused("CreateBatch",
            "CreateCommand and ExecuteNonQueryAsync, or a batch on a connection from OpenConnectionAsync");

    private static NotSupportedException Refused(string member, string instead) =>
        new($"GatedDataSource refuses {member}: every connection is leased through the gate, so use {instead} instead.")
            ;

    internal static Lease? LeaseOf(DbConnection? connection) =>
        connection is not null && s_leases.TryGetValue(connection, out var lease) ? lease : null;

    internal static bool OriginatesFrom(DbConnection connection, GatedDataSource source) =>
        LeaseOf(connection) is { IsCurrent: true } lease && lease.OriginatesFrom(source);

    internal sealed class Lease(DbLaneScope? scope, OrmDiagnostics diagnostics, GatedDataSource source,
        GateTicket? ticket)
    {
        private int _released;
        private readonly WeakReference<GatedDataSource> _source = new(source);

        internal bool IsCurrent => Volatile.Read(ref _released) == 0;

        internal bool OriginatesFrom(GatedDataSource source) =>
            _source.TryGetTarget(out var owner) && ReferenceEquals(owner, source);

        internal OrmDiagnostics Diagnostics { get; } = diagnostics;

        internal long ConnectionId { get; } = diagnostics.Active ? OrmDiagnostics.NextId() : 0;

        internal TransactionTrace? Transaction { get; set; }

        public void Acquire() => scope?.Acquire();

        // The gate ticket this lease holds, if it entered the gate; freed in the same exchange as the lane count.
        internal void ReleaseTicket() => ticket?.Release();

        internal void ReleaseStream()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) scope?.Release();
            ticket?.Release();
        }

        public void OnStateChange(object sender, StateChangeEventArgs e)
        {
            if (e.CurrentState is ConnectionState.Closed or ConnectionState.Broken)
            {
                if (Interlocked.Exchange(ref _released, 1) == 0) scope?.Release();
                ticket?.Release();
                return;
            }

            if (e.CurrentState != ConnectionState.Open || Volatile.Read(ref _released) == 0) return;
            throw new InvalidOperationException(
                "GatedDataSource refuses to re-open a connection it has already leased and released: "
                +
            "use OpenConnectionAsync or CreateCommand on the data source, which lease through LeaseAsync, the only leasing entry point."
            );
        }
    }

    internal sealed class GatedCommand : DbCommand
    {
        internal StatementKind Kind { get; set; } = StatementKind.Read;

        // The provider that reads a constraint violation of this command's statement; bound to the inner command that
        // runs it (ORML-292).
        internal ISqlProvider? Classifier { get; set; }

        private readonly GatedDataSource _gate;
        private readonly DbLaneKind _lane;
        private readonly DbConnection _connection;
        private readonly DbCommand _inner;

        public GatedCommand(GatedDataSource gate, DbLaneKind lane, DbConnection connection, string? commandText)
        {
            _gate = gate;
            _lane = lane;
            _connection = connection;
            try
            {
                _inner = connection.CreateCommand();
                if (commandText is not null) _inner.CommandText = commandText;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }

        private DbCommand Bound()
        {
            ConstraintViolations.BindClassifier(_inner, Classifier);
            return _inner;
        }

        [AllowNull]
        public override string CommandText
        {
            get => _inner.CommandText;
            set => _inner.CommandText = value;
        }

        public override int CommandTimeout
        {
            get => _inner.CommandTimeout;
            set => _inner.CommandTimeout = value;
        }

        public override CommandType CommandType
        {
            get => _inner.CommandType;
            set => _inner.CommandType = value;
        }

        public override UpdateRowSource UpdatedRowSource
        {
            get => _inner.UpdatedRowSource;
            set => _inner.UpdatedRowSource = value;
        }

        public override bool DesignTimeVisible
        {
            get => _inner.DesignTimeVisible;
            set => _inner.DesignTimeVisible = value;
        }

        protected override DbConnection? DbConnection
        {
            get => null;
            set => throw Refused("setting Connection on a data-source command",
            "OpenConnectionAsync and that connection's CreateCommand");
        }

        protected override DbTransaction? DbTransaction
        {
            get => null;
            set => throw Refused("setting Transaction on a data-source command",
            "OpenConnectionAsync and that connection's CreateCommand");
        }

        protected override DbParameterCollection DbParameterCollection => _inner.Parameters;

        protected override DbParameter CreateDbParameter() => _inner.CreateParameter();

        public override void Cancel() => _inner.Cancel();

        public override void Prepare() => throw Refused("Prepare", "an Execute*Async member");

        public override int ExecuteNonQuery() => throw Refused("ExecuteNonQuery", "ExecuteNonQueryAsync");

        public override object? ExecuteScalar() => throw Refused("ExecuteScalar", "ExecuteScalarAsync");

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
            throw Refused("ExecuteReader", "ExecuteReaderAsync");

        public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken)
        {
            await _gate.LeaseAsync(_connection, true, _lane, cancellationToken);
            try
            {
                return await Bound().RunNonQueryAsync(Kind, cancellationToken);
            }
            finally
            {
                await _connection.CloseAsync();
            }
        }

        public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
        {
            await _gate.LeaseAsync(_connection, true, _lane, cancellationToken);
            try
            {
                return await Bound().RunScalarAsync(Kind, cancellationToken);
            }
            finally
            {
                await _connection.CloseAsync();
            }
        }

        protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(
            CommandBehavior behavior, CancellationToken cancellationToken)
        {
            await _gate.LeaseAsync(_connection, true, _lane, cancellationToken);
            try
            {
                return await Bound().RunReaderAsync(Kind, cancellationToken, behavior | CommandBehavior.CloseConnection);
            }
            catch
            {
                await _connection.CloseAsync();
                throw;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                _connection.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await _inner.DisposeAsync();
            await _connection.DisposeAsync();
            base.Dispose(true);
            GC.SuppressFinalize(this);
        }
    }
}
