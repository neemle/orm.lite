using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Neemle.OrmLite.Tests.Unit.Fakes;

// A data source double: every connection it opens is counted, every command text a connection executes is recorded
// and handed with its parameter values to Executing, a query reads the single-column rows Reading answers for its text,
// and every transaction end is recorded in Finished. Nothing is sent anywhere.
internal sealed class RecordingDataSource : DbDataSource
{
    public int Opened { get; private set; }

    public List<string> Executed { get; } = [];

    public List<string> Finished { get; } = [];

    public Action<string, IReadOnlyList<object?>> Executing { get; set; } = (_, _) => { };

    public Func<string, IEnumerable<string>>? Reading { get; set; }

    [AllowNull]
    public override string ConnectionString => "recording";

    protected override DbConnection CreateDbConnection() => new RecordingConnection(this);

    // A data-source command, as a driver's own: it opens its connection when it runs.
    protected override DbCommand CreateDbCommand(string? commandText = null) =>
        new RecordingCommand(this, opensConnection: true) { CommandText = commandText ?? "" };

    internal void Open() => Opened++;

    private sealed class RecordingConnection(RecordingDataSource owner) : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;

        [AllowNull]
        public override string ConnectionString { get; set; } = "recording";

        public override string Database => "recording";

        public override string DataSource => "recording";

        public override string ServerVersion => "0";

        public override ConnectionState State => _state;

        public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

        public override void Close() => _state = ConnectionState.Closed;

        public override void Open()
        {
            owner.Open();
            _state = ConnectionState.Open;
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
            new RecordingTransaction(owner, this);

        protected override DbCommand CreateDbCommand() => new RecordingCommand(owner);
    }

    private sealed class RecordingTransaction(RecordingDataSource owner, DbConnection connection) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.Serializable;

        protected override DbConnection DbConnection => connection;

        public override void Commit() => owner.Finished.Add("commit");

        public override void Rollback() => owner.Finished.Add("rollback");
    }

    private sealed class RecordingCommand(RecordingDataSource owner, bool opensConnection = false) : DbCommand
    {
        private readonly RecordingParameters _parameters = new();

        [AllowNull]
        public override string CommandText { get; set; } = "";

        public override int CommandTimeout { get; set; }

        public override CommandType CommandType { get; set; }

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; }

        protected override DbParameterCollection DbParameterCollection => _parameters;

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel() { }

        public override int ExecuteNonQuery()
        {
            if (opensConnection) owner.Open();
            owner.Executed.Add(CommandText);
            owner.Executing(CommandText, _parameters.Values());
            return 0;
        }

        public override object? ExecuteScalar() => throw new NotSupportedException();

        public override void Prepare() { }

        protected override DbParameter CreateDbParameter() => new RecordingParameter();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            var reading = owner.Reading ?? throw new NotSupportedException();
            var table = new DataTable();
            table.Columns.Add("value", typeof(string));
            foreach (var value in reading(CommandText)) table.Rows.Add(value);
            return table.CreateDataReader();
        }
    }

    private sealed class RecordingParameter : DbParameter
    {
        public override DbType DbType { get; set; }

        public override ParameterDirection Direction { get; set; }

        public override bool IsNullable { get; set; }

        [AllowNull]
        public override string ParameterName { get; set; } = "";

        [AllowNull]
        public override string SourceColumn { get; set; } = "";

        public override object? Value { get; set; }

        public override bool SourceColumnNullMapping { get; set; }

        public override int Size { get; set; }

        public override void ResetDbType() { }
    }

    private sealed class RecordingParameters : DbParameterCollection
    {
        private readonly List<DbParameter> _items = [];

        internal IReadOnlyList<object?> Values() => _items.Select(p => p.Value).ToList();

        public override int Count => _items.Count;

        public override object SyncRoot => _items;

        public override int Add(object value)
        {
            _items.Add((DbParameter)value);
            return _items.Count - 1;
        }

        public override void AddRange(Array values) => throw new NotSupportedException();

        public override void Clear() => _items.Clear();

        public override bool Contains(object value) => throw new NotSupportedException();

        public override bool Contains(string value) => throw new NotSupportedException();

        public override void CopyTo(Array array, int index) => throw new NotSupportedException();

        public override IEnumerator GetEnumerator() => _items.GetEnumerator();

        public override int IndexOf(object value) => throw new NotSupportedException();

        public override int IndexOf(string parameterName) => throw new NotSupportedException();

        public override void Insert(int index, object value) => throw new NotSupportedException();

        public override void Remove(object value) => throw new NotSupportedException();

        public override void RemoveAt(int index) => throw new NotSupportedException();

        public override void RemoveAt(string parameterName) => throw new NotSupportedException();

        protected override DbParameter GetParameter(int index) => _items[index];

        protected override DbParameter GetParameter(string parameterName) => throw new NotSupportedException();

        protected override void SetParameter(int index, DbParameter value) => throw new NotSupportedException();

        protected override void SetParameter(string parameterName, DbParameter value) =>
            throw new NotSupportedException();
    }
}
