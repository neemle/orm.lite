using System.Collections;
using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.TableReads;

/// <summary>One command that reached the database double: its text, the connection and the transaction it ran on.</summary>
public sealed record TableSeen(string Text, int Connection, TableTransaction? Transaction, CancellationToken Token);

/// <summary>
/// A database double for the whole-row table read: connections and transactions are counted, every command is recorded in order
/// with the connection it ran on, and the answer comes from a route that maps the command text to a table of rows (a reader), or
/// to nothing (an empty reader). A reader counts the rows it hands out, so a test can see that a stream reads no row ahead. The
/// catalogue of either provider is scripted at the row level, as its own queries ask for it.
/// </summary>
public sealed class TableDatabase
{
    private int _connections;

    public Func<string, DataTable?> Route { get; set; } = _ => null;

    public Func<string, Exception?> Fault { get; set; } = _ => null;

    public List<TableSeen> Commands { get; } = [];

    public int Opened => _connections;

    public int Disposed { get; internal set; }

    public int Begun { get; private set; }

    // The rows the data statements handed out; a catalogue read is not counted.
    public int RowsRead { get; internal set; }

    public int ReadersDisposed { get; internal set; }

    // Called after a data row was handed out, with the number of data rows handed out so far.
    public Action<int>? OnRow { get; set; }

    public int Open => Opened - Disposed;

    public TableDataSource Source() => new(this);

    public OrmContext Context(ISqlProvider provider) => new(Source(), provider);

    // The commands of the providers' own catalogue reads; every other command is the data statement of a read.
    public static bool IsData(string text) =>
        !text.Contains("to_regclass", StringComparison.Ordinal) && !text.Contains("\"pg_attribute\"", StringComparison.Ordinal)
        && !text.Contains("\"pg_index\"", StringComparison.Ordinal) && !text.Contains("sqlite_schema", StringComparison.Ordinal)
        && !text.StartsWith("PRAGMA", StringComparison.Ordinal);

    internal int NextConnection() => ++_connections;

    internal void Transaction() => Begun++;

    internal DataTable? Answer(TableSeen seen)
    {
        Commands.Add(seen);
        if (Fault(seen.Text) is { } fault) throw fault;
        return Route(seen.Text);
    }
}

public sealed class TableDataSource(TableDatabase store) : DbDataSource
{
    public override string ConnectionString => "Data Source=table-double.db";

    protected override DbConnection CreateDbConnection() => new TableConnection(store);
}

public sealed class TableConnection(TableDatabase store) : DbConnection
{
    private System.Data.ConnectionState _state = System.Data.ConnectionState.Closed;

    public int Id { get; } = store.NextConnection();

    public TableDatabase Store => store;

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string ConnectionString { get; set; } = "Data Source=table-double.db";

    public override string Database => "table";

    public override string DataSource => "table";

    public override string ServerVersion => "1";

    public override System.Data.ConnectionState State => _state;

    public override void ChangeDatabase(string databaseName)
    {
    }

    public override void Close() => _state = System.Data.ConnectionState.Closed;

    public override void Open() => _state = System.Data.ConnectionState.Open;

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        store.Transaction();
        return new TableTransaction(this, isolationLevel);
    }

    protected override DbCommand CreateDbCommand() => new TableCommand(this);

    protected override void Dispose(bool disposing)
    {
        if (disposing && _state != System.Data.ConnectionState.Broken)
        {
            _state = System.Data.ConnectionState.Broken;
            store.Disposed++;
        }
        base.Dispose(disposing);
    }
}

public sealed class TableTransaction(TableConnection connection, IsolationLevel level) : DbTransaction
{
    public override IsolationLevel IsolationLevel => level;

    protected override DbConnection? DbConnection => connection;

    public override void Commit()
    {
    }

    public override void Rollback()
    {
    }
}

public sealed class TableCommand(TableConnection connection) : DbCommand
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

    public override int ExecuteNonQuery() => throw new NotSupportedException("a table read only reads.");

    public override object? ExecuteScalar() => throw new NotSupportedException("a table read only reads.");

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => Run(CancellationToken.None);

    protected override Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken) =>
        Task.FromResult(Run(cancellationToken));

    private DbDataReader Run(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var rows = connection.Store.Answer(new TableSeen(CommandText, connection.Id, DbTransaction as TableTransaction, token));
        return new CountingReader(connection.Store, (rows ?? new DataTable()).CreateDataReader(), TableDatabase.IsData(CommandText));
    }
}

/// <summary>A reader over a table of rows that counts every row it hands out and every disposal.</summary>
public sealed class CountingReader(TableDatabase store, DbDataReader inner, bool counts) : DbDataReader
{
    public override int Depth => inner.Depth;

    public override int FieldCount => inner.FieldCount;

    public override bool HasRows => inner.HasRows;

    public override bool IsClosed => inner.IsClosed;

    public override int RecordsAffected => inner.RecordsAffected;

    public override object this[int ordinal] => inner[ordinal];

    public override object this[string name] => inner[name];

    public override bool Read()
    {
        var more = inner.Read();
        if (more && counts)
        {
            store.RowsRead++;
            store.OnRow?.Invoke(store.RowsRead);
        }
        return more;
    }

    public override bool NextResult() => inner.NextResult();

    public override bool GetBoolean(int ordinal) => inner.GetBoolean(ordinal);

    public override byte GetByte(int ordinal) => inner.GetByte(ordinal);

    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) =>
        inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);

    public override char GetChar(int ordinal) => inner.GetChar(ordinal);

    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) =>
        inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);

    public override string GetDataTypeName(int ordinal) => inner.GetDataTypeName(ordinal);

    public override DateTime GetDateTime(int ordinal) => inner.GetDateTime(ordinal);

    public override decimal GetDecimal(int ordinal) => inner.GetDecimal(ordinal);

    public override double GetDouble(int ordinal) => inner.GetDouble(ordinal);

    public override IEnumerator GetEnumerator() => inner.GetEnumerator();

    public override Type GetFieldType(int ordinal) => inner.GetFieldType(ordinal);

    public override float GetFloat(int ordinal) => inner.GetFloat(ordinal);

    public override Guid GetGuid(int ordinal) => inner.GetGuid(ordinal);

    public override short GetInt16(int ordinal) => inner.GetInt16(ordinal);

    public override int GetInt32(int ordinal) => inner.GetInt32(ordinal);

    public override long GetInt64(int ordinal) => inner.GetInt64(ordinal);

    public override string GetName(int ordinal) => inner.GetName(ordinal);

    public override int GetOrdinal(string name) => inner.GetOrdinal(name);

    public override string GetString(int ordinal) => inner.GetString(ordinal);

    public override object GetValue(int ordinal) => inner.GetValue(ordinal);

    public override int GetValues(object[] values) => inner.GetValues(values);

    public override bool IsDBNull(int ordinal) => inner.IsDBNull(ordinal);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            store.ReadersDisposed++;
            inner.Dispose();
        }
        base.Dispose(disposing);
    }
}
