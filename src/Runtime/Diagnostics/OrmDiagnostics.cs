using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Diagnostics;

namespace Neemle.OrmLite;

internal sealed class OrmDiagnostics
{
    internal const string SourceName = "Neemle.OrmLite";

    // The activity tag that names the maintenance operation of a StatementKind.Maintenance statement.
    internal const string OperationTag = "orm.operation";

    internal static readonly ActivitySource Source = new(SourceName);

    private static int s_active;

    private static long s_ids;

    private readonly string _provider;

    private readonly IOrmDiagnosticsSink? _sink;

    private readonly OrmLogLevel _statementLevel;

    private readonly TimeSpan _slow;

    private readonly OrmLogLevel _slowLevel;

    private readonly OrmLogLevel _transactionLevel;

    private readonly double _sampleRate;

    private readonly bool _logParameters;

    private readonly int _parameterMaxLength;

    private OrmDiagnostics(string provider, OrmLiteDiagnosticsOptions? options)
    {
        _provider = provider;
        if (options is null || !options.Reports) return;
        _sink = options.Sink;
        _statementLevel = options.StatementLevel;
        _slow = options.SlowThreshold;
        _slowLevel = options.SlowLevel;
        _transactionLevel = options.TransactionLevel;
        _sampleRate = options.SampleRate;
        _logParameters = options.LogParameters;
        _parameterMaxLength = options.ParameterMaxLength;
        Interlocked.Exchange(ref s_active, 1);
    }

    internal static bool Possible => Volatile.Read(ref s_active) != 0 || Source.HasListeners();

    internal static OrmDiagnostics Create(ISqlProvider provider, OrmLiteDiagnosticsOptions options)
    {
        options.Validate();
        return new OrmDiagnostics(provider.Id, options);
    }

    internal static OrmDiagnostics Disabled(ISqlProvider provider) => new(provider.Id, null);

    internal bool Active => _sink is not null;

    internal static long NextId() => Interlocked.Increment(ref s_ids);

    internal readonly record struct StatementRun(
        DbCommand Command, StatementKind Kind, GatedDataSource.Lease Lease, MaintenanceOperation? Operation = null,
        CommandBehavior Behavior = CommandBehavior.Default);

    internal async Task<T> RunAsync<T>(StatementRun statement,
        Func<StatementRun, CancellationToken, Task<T>> run, Func<T, int?> rows, CancellationToken ct)
    {
        var command = statement.Command;
        using var activity = Source.StartActivity("orm.statement", ActivityKind.Client);
        if (activity is { IsAllDataRequested: true })
        {
            activity.SetTag("db.system", _provider);
            activity.SetTag("db.statement", command.CommandText);
            if (statement.Operation is { } named) activity.SetTag(OperationTag, named.ToString());
        }
        if (_sink is null) return await run(statement, ct);

        var start = Stopwatch.GetTimestamp();
        Exception? error = null;
        int? affected = null;
        try
        {
            var result = await run(statement, ct);
            affected = rows(result);
            return result;
        }
        catch (Exception e)
        {
            error = e;
            throw;
        }
        finally
        {
            Report(statement, Stopwatch.GetElapsedTime(start), affected, error);
        }
    }

    internal async Task<T> RunGraphSaveAsync<T>(GraphSaveDiagnosticRun request,
        Func<Task<T>> run, Func<T, int?> rows)
    {
        using var activity = Source.StartActivity("orm.graph-save", ActivityKind.Client);
        if (activity is { IsAllDataRequested: true })
        {
            activity.SetTag("db.system", _provider);
            activity.SetTag("db.statement", "graph-save");
        }
        if (_sink is null) return await run();
        var start = Stopwatch.GetTimestamp();
        var failed = false;
        int? affected = null;
        try
        {
            var result = await run();
            affected = rows(result);
            return result;
        }
        catch { failed = true; throw; }
        finally
        {
            ReportGraphSave(request, new GraphSaveDiagnosticOutcome(Stopwatch.GetElapsedTime(start), affected, failed));
        }
    }

    private void ReportGraphSave(GraphSaveDiagnosticRun request, GraphSaveDiagnosticOutcome outcome)
    {
        var trace = request.Lease.Transaction;
        trace?.Count();
        var slow = _slow > TimeSpan.Zero && _slowLevel != OrmLogLevel.None && outcome.Elapsed >= _slow;
        OrmLogLevel? level = outcome.Failed ? OrmLogLevel.Error : null;
        if (slow) level = Raise(level, _slowLevel);
        if (_statementLevel != OrmLogLevel.None && Sampled()) level = Raise(level, _statementLevel);
        if (level is not { } reported) return;
        try
        {
            _sink!.OnStatement(new StatementEvent(reported, _provider, request.Kind, "graph-save",
                request.Command.Parameters.Count, null, outcome.Elapsed, outcome.Affected, request.Lease.ConnectionId,
                trace?.Id, slow, outcome.Failed ? new GraphSaveDiagnosticError() : null));
        }
        catch { }
    }

    internal void Emit(TransactionEvent transaction)
    {
        if (_sink is null || _transactionLevel == OrmLogLevel.None) return;
        try
        {
            _sink.OnTransaction(transaction with { Level = _transactionLevel });
        }
        catch
        {
        }
    }

    internal string Provider => _provider;

    private void Report(StatementRun statement, TimeSpan elapsed, int? affected, Exception? error)
    {
        var command = statement.Command;
        var trace = statement.Lease.Transaction;
        trace?.Count();
        var slow = _slow > TimeSpan.Zero && _slowLevel != OrmLogLevel.None && elapsed >= _slow;
        OrmLogLevel? level = error is null ? null : OrmLogLevel.Error;
        if (slow) level = Raise(level, _slowLevel);
        if (_statementLevel != OrmLogLevel.None && Sampled()) level = Raise(level, _statementLevel);
        if (level is not { } reported) return;

        try
        {
            _sink!.OnStatement(new StatementEvent(
                reported, _provider, statement.Kind, command.CommandText, command.Parameters.Count,
                _logParameters ? Describe(command.Parameters) : null,
                elapsed, affected, statement.Lease.ConnectionId, trace?.Id, slow, error)
                { Operation = statement.Operation });
        }
        catch
        {
        }
    }

    private bool Sampled() => _sampleRate >= 1 || Random.Shared.NextDouble() < _sampleRate;

    private static OrmLogLevel Raise(OrmLogLevel? current, OrmLogLevel next) =>
        current is { } held && held > next ? held : next;

    private List<LoggedParameter> Describe(DbParameterCollection parameters)
    {
        var described = new List<LoggedParameter>(parameters.Count);
        foreach (DbParameter parameter in parameters)
            described.Add(new LoggedParameter(parameter.ParameterName, ParameterRedactor.Describe(parameter.ParameterName, parameter.Value, _parameterMaxLength)));
        return described;
    }
}

internal static class DbCommandDiagnostics
{
    internal static Task<int> RunNonQueryAsync(this DbCommand command, StatementKind kind, CancellationToken ct = default) =>
        command.Translated(kind, (command, kind, ct), static s => NonQuery(s.command, s.kind, s.ct));

    internal static Task<object?> RunScalarAsync(this DbCommand command, StatementKind kind, CancellationToken ct = default) =>
        command.Translated(kind, (command, kind, ct), static s => Scalar(s.command, s.kind, s.ct));

    internal static Task<DbDataReader> RunReaderAsync(
        this DbCommand command, StatementKind kind, CancellationToken ct = default, CommandBehavior behavior = CommandBehavior.Default) =>
        command.Translated(kind, (command, kind, ct, behavior), static s => Reader(s.command, s.kind, s.behavior, s.ct));

    private static Task<int> NonQuery(DbCommand command, StatementKind kind, CancellationToken ct) =>
        Lease(command) is { } lease
            ? lease.Diagnostics.RunAsync(new(command, kind, lease), static (s, t) => s.Command.ExecuteNonQueryAsync(t),
                static n => n, ct)
            : command.ExecuteNonQueryAsync(ct);

    private static Task<object?> Scalar(DbCommand command, StatementKind kind, CancellationToken ct) =>
        Lease(command) is { } lease
            ? lease.Diagnostics.RunAsync(new(command, kind, lease), static (s, t) => s.Command.ExecuteScalarAsync(t),
                static _ => null, ct)
            : command.ExecuteScalarAsync(ct);

    private static Task<DbDataReader> Reader(DbCommand command, StatementKind kind, CommandBehavior behavior, CancellationToken ct) =>
        Lease(command) is { } lease
            ? lease.Diagnostics.RunAsync(new(command, kind, lease, Behavior: behavior),
                static (s, t) => s.Command.ExecuteReaderAsync(s.Behavior, t), static _ => null, ct)
            : command.ExecuteReaderAsync(behavior, ct);

    // A maintenance command: one event of kind Maintenance that names its operation. The statement is everything the
    // library does for the command: executing it, the provider's read of the answer, and disposing the reader. Its
    // Elapsed, its Error (the exception the caller gets, never wrapped) and its activity cover all three, and the event
    // is reported once, after the reader is disposed. The leased and the unleased path share the one Answer, so they
    // cannot drift. When the read throws, its exception is the one recorded and thrown even if the reader's disposal
    // also fails; when the read succeeds and the disposal fails, the disposal's exception is.
    internal static Task<T> RunMaintenanceAsync<T>(this DbCommand command, MaintenanceOperation operation,
        Func<DbDataReader, ValueTask<T>> read, CancellationToken ct)
    {
        async Task<T> Answer(DbCommand c, CancellationToken t)
        {
            var reader = await c.ExecuteReaderAsync(t);
            T answer;
            try
            {
                answer = await read(reader);
            }
            catch
            {
                // The read's own exception is the failure: a reader that also fails to dispose never replaces it.
                try { await reader.DisposeAsync(); } catch { }
                throw;
            }
            // A read that succeeded and a disposal that fails: that exception is the failure.
            await reader.DisposeAsync();
            return answer;
        }

        return Lease(command) is { } lease
            ? lease.Diagnostics.RunAsync<T>(
                new(command, StatementKind.Maintenance, lease, operation), (s, t) => Answer(s.Command, t),
                static _ => null, ct)
            : Answer(command, ct);
    }

    internal static Task<int> RunGraphSaveNonQueryAsync(this DbCommand command, CancellationToken ct) =>
        command.Translated(StatementKind.Write, (command, ct), static s => GraphSaveNonQuery(s.command, s.ct));

    private static Task<int> GraphSaveNonQuery(DbCommand command, CancellationToken ct) =>
        Lease(command) is { } lease
            ? LeasedGraphSaveNonQuery(command, lease, ct)
            : command.ExecuteNonQueryAsync(ct);

    private static Task<int> LeasedGraphSaveNonQuery(
        DbCommand command, GatedDataSource.Lease lease, CancellationToken ct) =>
        lease.Diagnostics.RunGraphSaveAsync(new GraphSaveDiagnosticRun(command, StatementKind.Write, lease),
            () => command.ExecuteNonQueryAsync(ct), static n => n);

    internal static Task<object?> RunGraphSaveScalarAsync(this DbCommand command, CancellationToken ct) =>
        Lease(command) is { } lease
            ? LeasedGraphSaveScalar(command, lease, ct)
            : command.ExecuteScalarAsync(ct);

    private static Task<object?> LeasedGraphSaveScalar(
        DbCommand command, GatedDataSource.Lease lease, CancellationToken ct) =>
        lease.Diagnostics.RunGraphSaveAsync(new GraphSaveDiagnosticRun(command, StatementKind.Read, lease),
            () => command.ExecuteScalarAsync(ct), static _ => null);

    private static readonly ConcurrentDictionary<Type, bool> s_connectionless = new();

    private static GatedDataSource.Lease? Lease(DbCommand command) =>
        OrmDiagnostics.Possible ? GatedDataSource.LeaseOf(ConnectionOf(command)) : null;

    internal static DbConnection? ConnectionOf(DbCommand command)
    {
        var type = command.GetType();
        if (s_connectionless.ContainsKey(type)) return null;
        try
        {
            return command.Connection;
        }
        catch (NotSupportedException)
        {
            s_connectionless[type] = true;
            return null;
        }
    }
}

internal sealed class TransactionTrace : IDisposable
{
    private readonly GatedDataSource.Lease _lease;

    private readonly long _start = Stopwatch.GetTimestamp();

    private int _statements;

    private int _finished;

    private TransactionTrace(GatedDataSource.Lease lease)
    {
        _lease = lease;
        Id = OrmDiagnostics.NextId();
    }

    internal long Id { get; }

    internal static TransactionTrace? Begin(DbConnection connection)
    {
        if (!OrmDiagnostics.Possible || GatedDataSource.LeaseOf(connection) is not { Diagnostics.Active: true } lease) return null;
        var trace = new TransactionTrace(lease);
        lease.Transaction = trace;
        trace.Emit(TransactionPhase.Begin);
        return trace;
    }

    internal void Count() => Interlocked.Increment(ref _statements);

    internal void Commit() => Finish(TransactionPhase.Commit);

    internal void Abandon()
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0) return;
        if (ReferenceEquals(_lease.Transaction, this)) _lease.Transaction = null;
    }

    public void Dispose() => Finish(TransactionPhase.Rollback);

    private void Finish(TransactionPhase phase)
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0) return;
        if (ReferenceEquals(_lease.Transaction, this)) _lease.Transaction = null;
        Emit(phase);
    }

    private void Emit(TransactionPhase phase) =>
        _lease.Diagnostics.Emit(new TransactionEvent(
            OrmLogLevel.None, _lease.Diagnostics.Provider, phase, _lease.ConnectionId, Id,
            Stopwatch.GetElapsedTime(_start), Volatile.Read(ref _statements)));
}
