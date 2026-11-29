using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Neemle.OrmLite.Tests.Unit.Fakes;

// A data source double: every connection it opens is counted, and every command text a connection executes is
// recorded. Nothing is sent anywhere.
internal sealed class RecordingDataSource : DbDataSource
{
    public int Opened { get; private set; }

    public List<string> Executed { get; } = [];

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

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => new RecordingCommand(owner);
    }

    private sealed class RecordingCommand(RecordingDataSource owner, bool opensConnection = false) : DbCommand
    {
        [AllowNull]
        public override string CommandText { get; set; } = "";

        public override int CommandTimeout { get; set; }

        public override CommandType CommandType { get; set; }

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; }

        protected override DbParameterCollection DbParameterCollection => throw new NotSupportedException();

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel() { }

        public override int ExecuteNonQuery()
        {
            if (opensConnection) owner.Open();
            owner.Executed.Add(CommandText);
            return 0;
        }

        public override object? ExecuteScalar() => throw new NotSupportedException();

        public override void Prepare() { }

        protected override DbParameter CreateDbParameter() => throw new NotSupportedException();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();
    }
}
