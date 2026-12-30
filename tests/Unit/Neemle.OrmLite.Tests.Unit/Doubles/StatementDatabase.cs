using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Doubles;

/// <summary>
/// A database double for the executor of a typed statement: it supports transactions, answers each command from a
/// queue (an int for a non-query, a scalar, a DataTable for a reader) and records, for every command that reached it,
/// the text, the bound values, the connection and the transaction it ran on and the token it was given. A command whose
/// token was already cancelled throws before it is recorded, as the drivers do.
/// </summary>
public sealed class StatementDatabase
{
    private readonly Queue<object?> _answers = new();
    private int _connections;

    public List<StatementSeen> Commands { get; } = [];

    public Func<StatementSeen, object?>? Route { get; init; }

    public int Opened => _connections;

    public int Begun { get; private set; }

    public int Committed { get; private set; }

    public int RolledBack { get; private set; }

    public StatementDatabase Answer(object? answer)
    {
        _answers.Enqueue(answer);
        return this;
    }

    public StatementDataSource Source() => new(this);

    public OrmContext Context(ISqlProvider? provider = null) => new(Source(), provider ?? Postgres.PostgresProvider.Instance);

    internal int NextConnection() => ++_connections;

    internal void Transaction() => Begun++;

    internal void Commit() => Committed++;

    internal void Rollback() => RolledBack++;

    internal object? Next(StatementSeen seen)
    {
        Commands.Add(seen);
        var answer = _answers.Count > 0 ? _answers.Dequeue() : Route?.Invoke(seen);
        if (answer is Exception failure) throw failure;
        return answer;
    }
}

public sealed record StatementSeen(
    string Text,
    IReadOnlyDictionary<string, object?> Values,
    int Connection,
    StatementTransaction? Transaction,
    CancellationToken Token);

public sealed class StatementDataSource(StatementDatabase store) : DbDataSource
{
    public override string ConnectionString => "Data Source=statement-double.db";

    protected override DbConnection CreateDbConnection() => new StatementConnection(store);
}

public sealed class StatementConnection(StatementDatabase store) : DbConnection
{
    private ConnectionState _state = ConnectionState.Closed;

    public int Id { get; } = store.NextConnection();

    public StatementDatabase Store => store;

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string ConnectionString { get; set; } = "Data Source=statement-double.db";

    public override string Database => "statement";

    public override string DataSource => "statement";

    public override string ServerVersion => "1";

    public override ConnectionState State => _state;

    public override void ChangeDatabase(string databaseName)
    {
    }

    public override void Close() => _state = ConnectionState.Closed;

    public override void Open() => _state = ConnectionState.Open;

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        store.Transaction();
        return new StatementTransaction(this, isolationLevel);
    }

    protected override DbCommand CreateDbCommand() => new StatementCommand(this);
}

public sealed class StatementTransaction(StatementConnection connection, IsolationLevel level) : DbTransaction
{
    public override IsolationLevel IsolationLevel => level;

    protected override DbConnection? DbConnection => connection;

    public override void Commit() => connection.Store.Commit();

    public override void Rollback() => connection.Store.Rollback();
}

public sealed class StatementCommand(StatementConnection connection) : DbCommand
{
    private readonly FakeParameterCollection _parameters = new();

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string CommandText { get; set; } = "";

    public override int CommandTimeout { get; set; } = 30;

    public override CommandType CommandType { get; set; } = CommandType.Text;

    public override bool DesignTimeVisible { get; set; }

    public override UpdateRowSource UpdatedRowSource { get; set; }

    protected override DbConnection? DbConnection { get; set; } = connection;

    protected override DbParameterCollection DbParameterCollection => _parameters;

    protected override DbTransaction? DbTransaction { get; set; }

    public override void Cancel()
    {
    }

    public override void Prepare()
    {
    }

    protected override DbParameter CreateDbParameter() => new FakeParameter();

    public override int ExecuteNonQuery() => Run(CancellationToken.None) is int rows ? rows : 1;

    public override object? ExecuteScalar() => Run(CancellationToken.None);

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
        new DataTableReader(Run(CancellationToken.None) as DataTable ?? new DataTable());

    public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Run(cancellationToken) is int rows ? rows : 1);

    public override Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Run(cancellationToken));

    protected override Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken) =>
        Task.FromResult<DbDataReader>(new DataTableReader(Run(cancellationToken) as DataTable ?? new DataTable()));

    private object? Run(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return connection.Store.Next(new StatementSeen(
            CommandText,
            _parameters.Items.ToDictionary(p => p.ParameterName, p => p.Value, StringComparer.Ordinal),
            connection.Id,
            DbTransaction as StatementTransaction,
            token));
    }
}
