using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Doubles;

/// <summary>
/// A scripted database: every executed command is recorded (text and bound values) and answered from the queue of
/// answers, in order; an empty queue answers 1 affected row, a null scalar and no rows.
/// </summary>
public sealed class FakeDatabase
{
    private readonly Queue<object?> _answers = new();

    public List<(string Text, IReadOnlyDictionary<string, object?> Values)> Executed { get; } = [];

    public FakeDatabase Answer(object? answer)
    {
        _answers.Enqueue(answer);
        return this;
    }

    public FakeDataSource Source() => new(this);

    public OrmContext Context() => new(Source(), Postgres.PostgresProvider.Instance);

    internal object? Next(string text, IReadOnlyDictionary<string, object?> values)
    {
        Executed.Add((text, values));
        return _answers.Count > 0 ? _answers.Dequeue() : null;
    }

    /// <summary>One row of named columns, for a reader answer.</summary>
    public static DataTable Rows(params (string Column, object? Value)[][] rows)
    {
        var table = new DataTable();
        foreach (var (column, value) in rows.SelectMany(r => r).DistinctBy(c => c.Column))
            table.Columns.Add(column, value?.GetType() ?? typeof(object));
        foreach (var row in rows) table.Rows.Add(row.Select(c => c.Value ?? DBNull.Value).ToArray());
        return table;
    }
}

public sealed class FakeDataSource(FakeDatabase store) : DbDataSource
{
    public override string ConnectionString => "fake";

    protected override DbConnection CreateDbConnection() => new FakeConnection(store);
}

public sealed class FakeConnection(FakeDatabase store) : DbConnection
{
    private ConnectionState _state = ConnectionState.Closed;

    public FakeDatabase Store => store;

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string ConnectionString { get; set; } = "fake";

    public override string Database => "fake";

    public override string DataSource => "fake";

    public override string ServerVersion => "1";

    public override ConnectionState State => _state;

    public override void ChangeDatabase(string databaseName)
    {
    }

    public override void Close() => _state = ConnectionState.Closed;

    public override void Open() => _state = ConnectionState.Open;

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
        throw new NotSupportedException();

    protected override DbCommand CreateDbCommand() => new FakeCommand(this);
}

public sealed class FakeCommand(FakeConnection connection) : DbCommand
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

    public override int ExecuteNonQuery() => Next() is int rows ? rows : 1;

    public override object? ExecuteScalar() => Next();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
        new DataTableReader(Next() as DataTable ?? new DataTable());

    private object? Next() => connection.Store.Next(CommandText,
        _parameters.Items.ToDictionary(p => p.ParameterName, p => p.Value, StringComparer.Ordinal));
}
