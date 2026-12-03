using System.Data.Common;

namespace Neemle.OrmLite;

internal sealed class StreamCursor<T>(StreamReadSnapshot<T> snapshot)
{
    // Run once per open, after the connection is open and before the command exists; never per row.
    private readonly Action? _currentCheck;
    private DbConnection? _connection;
    private DbCommand? _command;
    private DbDataReader? _reader;
    private BorrowedStreamLease? _lease;

    internal StreamCursor(StreamReadSnapshot<T> snapshot, Action currentCheck) : this(snapshot) =>
        _currentCheck = currentCheck;

    // The row map of this enumeration: the snapshot's own, or the one its prepare step made on this cursor's connection.
    internal Func<DbDataReader, T> Map { get; private set; } = snapshot.Map!;

    internal DbDataReader Reader => _reader ?? throw new QueryStreamException(QueryStreamError.InvalidState);

    internal void Validate()
    {
        if (snapshot.Borrowed is { } borrowed) StreamResourceChecks.Validate(snapshot.Binding, borrowed);
    }

    internal async Task OpenAsync(CancellationToken ct)
    {
        if (snapshot.Borrowed is { } borrowed)
        {
            Validate();
            _lease = BorrowedStreamLease.TryAcquire(borrowed.Connection);
            _connection = borrowed.Connection;
        }
        else
        {
            var source = snapshot.Binding.DataSource;
            _connection = source is GatedDataSource gated
                ? await gated.OpenStreamConnectionAsync(ct) : await source.OpenConnectionAsync(ct);
        }
        ct.ThrowIfCancellationRequested();
        _currentCheck?.Invoke();
        Validate();
        _command = _connection.CreateCommand();
        var statement = await PrepareAsync(ct);
        _command.CommandText = statement.Text;
        _command.Transaction = snapshot.Borrowed?.Transaction;
        foreach (var parameter in statement.Parameters)
            _command.AddParam(parameter.Name, parameter.Value ?? DBNull.Value);
        _reader = await _command.RunReaderAsync(statement.Kind, ct);
        Validate();
    }

    // The connection is assigned before this runs, so a prepare that fails is cleaned up like a read that fails.
    private async Task<Statement> PrepareAsync(CancellationToken ct)
    {
        if (snapshot.Prepare is not { } prepare) return snapshot.FreshStatement();
        var prepared = await prepare(_connection!, snapshot.Borrowed?.Transaction, ct);
        Map = prepared.Map;
        return StreamParameterValues.Copy(prepared.Statement);
    }

    internal async Task CleanupAsync(StreamCleanup cleanup)
    {
        var reader = _reader;
        var command = _command;
        var connection = _connection;
        _reader = null; _command = null; _connection = null;
        var certain = true;
        if (reader is not null) certain &= await cleanup.Attempt(reader.DisposeAsync);
        if (command is not null) certain &= await cleanup.Attempt(command.DisposeAsync);
        if (connection is not null && snapshot.Borrowed is null)
        {
            var disposed = await cleanup.Attempt(connection.DisposeAsync);
            if (disposed) GatedDataSource.LeaseOf(connection)?.ReleaseStream();
        }
        if (_lease is null) return;
        if (!certain) _lease.Uncertain();
        await cleanup.Attempt(_lease.DisposeAsync);
        _lease = null;
    }
}
