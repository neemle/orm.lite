using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// A driver double with transactions that writes one line per event into a shared log, so a test reads the order of what
// reached the driver: BEGIN, COMMIT and ROLLBACK, and every command as "[timeout] text". A command whose text contains a
// registered fragment throws the registered error. It opens no connection to anything.
internal sealed class UnitLog
{
    private readonly List<(string Fragment, Exception Error)> _failures = [];

    public List<string> Lines { get; } = [];

    // The versions the history table answers with when it is read.
    public List<string> Applied { get; } = [];

    public List<(string Text, int Timeout, IReadOnlyList<object?> Values, int Transaction)> Commands { get; } = [];

    // The number of the transaction now open, 0 outside one; the n-th BEGIN opens transaction n.
    internal int Open { get; set; }

    private int _begun;

    internal void Begin()
    {
        Lines.Add("BEGIN");
        Open = ++_begun;
    }

    // The commands of the transaction that recorded this migration version in the history table (its insert, or the
    // delete of a revert).
    public List<(string Text, int Timeout)> UnitOf(string version)
    {
        var transaction = Commands.Single(c =>
            (c.Text.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal)
                || c.Text.StartsWith("DELETE FROM \"schema_migrations\"", StringComparison.Ordinal))
            && c.Values.Contains(version)).Transaction;
        return Commands.Where(c => c.Transaction == transaction).Select(c => (c.Text, c.Timeout)).ToList();
    }

    public UnitLog FailOn(string fragment, Exception error)
    {
        _failures.Add((fragment, error));
        return this;
    }

    public int IndexOf(string fragment) =>
        Lines.FindIndex(line => line.Contains(fragment, StringComparison.Ordinal));

    internal void Record(string text, int timeout, IReadOnlyList<object?> values)
    {
        Lines.Add($"[{timeout}] {text}");
        Commands.Add((text, timeout, values, Open));
        foreach (var (fragment, error) in _failures)
            if (text.Contains(fragment, StringComparison.Ordinal)) throw error;
    }
}

internal sealed class UnitSource(UnitLog log) : DbDataSource
{
    public override string ConnectionString => "unit://migrations";

    protected override DbConnection CreateDbConnection() => new UnitConnection(log);
}

internal sealed class UnitConnection(UnitLog log) : DbConnection
{
    private ConnectionState _state = ConnectionState.Closed;

    [AllowNull]
    public override string ConnectionString { get; set; } = "unit://migrations";

    public override string Database => "unit";

    public override string DataSource => "unit";

    public override string ServerVersion => "1";

    public override ConnectionState State => _state;

    public override void ChangeDatabase(string databaseName)
    {
    }

    public override void Open() => _state = ConnectionState.Open;

    public override void Close() => _state = ConnectionState.Closed;

    internal UnitLog Log => log;

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        log.Begin();
        return new UnitTransaction(this);
    }

    protected override DbCommand CreateDbCommand() => new UnitCommand(this);
}

internal sealed class UnitTransaction(UnitConnection connection) : DbTransaction
{
    private bool _done;

    public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

    protected override DbConnection DbConnection => connection;

    public override void Commit() => Finish("COMMIT");

    public override void Rollback() => Finish("ROLLBACK");

    // A transaction disposed without a commit is rolled back, as a real driver does.
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_done) Finish("ROLLBACK");
        base.Dispose(disposing);
    }

    private void Finish(string line)
    {
        _done = true;
        connection.Log.Lines.Add(line);
        connection.Log.Open = 0;
    }
}

internal sealed class UnitCommand(UnitConnection connection) : DbCommand
{
    private readonly DriverParameters _parameters = new();

    [AllowNull]
    public override string CommandText { get; set; } = "";

    public override int CommandTimeout { get; set; }

    public override CommandType CommandType { get; set; }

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

    protected override DbParameter CreateDbParameter() => new DriverParameter();

    private void Record() => connection.Log.Record(
        CommandText, CommandTimeout, _parameters.Cast<DbParameter>().Select(p => p.Value).ToList());

    public override int ExecuteNonQuery()
    {
        Record();
        return 1;
    }

    public override object? ExecuteScalar()
    {
        Record();
        return null;
    }

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        Record();
        var rows = new DataTable();
        rows.Columns.Add("version", typeof(string));
        if (CommandText.Contains("FROM \"schema_migrations\"", StringComparison.Ordinal))
            foreach (var version in connection.Log.Applied) rows.Rows.Add(version);
        return rows.CreateDataReader();
    }
}
