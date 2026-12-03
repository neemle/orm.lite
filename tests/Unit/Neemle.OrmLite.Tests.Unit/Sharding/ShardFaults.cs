using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Sharding;

// A unit of work over doubles whose release can be made to fail, and whose statement can be made to fail: the two
// things ShardedTable has to tell apart. Nothing here opens a file or a connection; the statement answers "one row" and
// the catalogue answers with the mapped columns of ShardRow.
internal static class ShardFaults
{
    internal sealed class CleanupFailure() : Exception("the double cannot release the connection.");

    internal sealed class DriverFailure() : Exception("the double's statement fails.");

    internal sealed class Behaviour
    {
        internal bool FailStatement { get; set; }

        internal bool FailRelease { get; set; }

        internal bool Committed { get; set; }

        internal int Released { get; set; }
    }

    internal static Task<UnitOfWork> BeginAsync(Behaviour behaviour, CancellationToken ct)
    {
        var context = new OrmContext(new Source(behaviour), new Provider());
        return UnitOfWork.BeginAsync(context, ct);
    }

    internal static ISqlProvider ProviderDouble() => new Provider();

    private sealed class Provider : ISqlProvider
    {
        public string Id => PostgresProvider.Instance.Id;

        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities;

        public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();

        public Node Lower(Node tree) => PostgresProvider.Instance.Lower(tree);

        public ISchemaCatalog CreateCatalog(DbConnection connection, DbTransaction? transaction = null) =>
            new Catalog();
    }

    private sealed class Catalog : ISchemaCatalog
    {
        public Task<bool> TableExistsAsync(string table, CancellationToken ct = default) => Task.FromResult(true);

        public Task<CatalogView?> ViewAsync(string view, CancellationToken ct = default) =>
            Task.FromResult<CatalogView?>(null);

        public Task<IReadOnlyList<CatalogColumn>> ColumnsAsync(string table, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CatalogColumn>>(ShardFixtures.Descriptor().Columns
                .Select(c => new CatalogColumn(c.Column, "x", false, 0)).ToList());

        public Task<IReadOnlyList<CatalogIndex>> IndexesAsync(string table, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CatalogIndex>>([]);

        public Task<IReadOnlyList<CatalogForeignKey>> ForeignKeysAsync(string table, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CatalogForeignKey>>([]);
    }

    private sealed class Source(Behaviour behaviour) : DbDataSource
    {
        public override string ConnectionString => "Data Source=shard-fault.db";

        protected override DbConnection CreateDbConnection() => new Connection(behaviour);
    }

    private sealed class Connection(Behaviour behaviour) : DbConnection
    {
        internal Behaviour Behaviour => behaviour;

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ConnectionString { get; set; } = "Data Source=shard-fault.db";

        public override string Database => "shard-fault";

        public override string DataSource => "shard-fault";

        public override string ServerVersion => "1";

        public override ConnectionState State => ConnectionState.Open;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close()
        {
        }

        public override void Open()
        {
        }

        public override ValueTask DisposeAsync()
        {
            behaviour.Released++;
            return behaviour.FailRelease ? ValueTask.FromException(new CleanupFailure()) : ValueTask.CompletedTask;
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new Transaction(this);

        protected override DbCommand CreateDbCommand() => new Command(this);
    }

    private sealed class Transaction(Connection connection) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.Serializable;

        protected override DbConnection DbConnection => connection;

        public override void Commit() => connection.Behaviour.Committed = true;

        public override void Rollback()
        {
        }
    }

    private sealed class Command(Connection connection) : DbCommand
    {
        private readonly Doubles.FakeParameterCollection _parameters = new();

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

        protected override DbParameter CreateDbParameter() => new Doubles.FakeParameter();

        public override int ExecuteNonQuery() =>
            connection.Behaviour.FailStatement ? throw new DriverFailure() : 1;

        public override object? ExecuteScalar() => null;

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
            throw new NotSupportedException("the double answers writes only");
    }
}
