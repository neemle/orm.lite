// §803 FULL proposal (ORML-276, FULL, round 1); placed unchanged.
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SqlitePlannerTimeoutAttackTests
{
    [Theory]
    [InlineData("catalog")]
    [InlineData("verification")]
    [InlineData("pragmas")]
    public async Task L3_Every_planner_command_receives_statement_timeout(
        string phase)
    {
        var options = new OrmLiteOptions
        {
            Provider = "sqlite",
            ConnectionString =
                $"Data Source=timeout_attack_{Guid.NewGuid():N};" +
                "Mode=Memory;Cache=Shared;Pooling=False;Default Timeout=30"
        };

        await using var source = SqliteProviderFactory.Instance.CreateDataSource(
            options, DbLaneKind.Request);
        await using var keeper = await source.OpenConnectionAsync();

        await using (var setup = keeper.CreateCommand())
        {
            setup.CommandText =
                "CREATE TABLE parent (id INTEGER PRIMARY KEY);" +
                "CREATE TABLE child (id INTEGER PRIMARY KEY, parent_id INTEGER);";
            await setup.ExecuteNonQueryAsync();
        }

        var provider = new ProbedProvider();
        var builder = new MigrationBuilder(provider)
            .LockTimeout(TimeSpan.FromSeconds(20))
            .StatementTimeout(TimeSpan.FromSeconds(1))
            .AddForeignKey("fk_child_parent", "child", "parent_id", "parent", "id");

        var migration = MigrationContribution.Of(
            "0100_add_fk",
            Reversibility.Reversible,
            builder.Nodes,
            options: builder.Options);

        await MigrationRunner.RunAsync(source, provider, [migration]);

        var selected = provider.Seen.Where(command => phase switch
        {
            "catalog" => command.InTransaction &&
                !command.Text.Contains(
                    "foreign_key_check", StringComparison.OrdinalIgnoreCase),
            "verification" => command.Text.Contains(
                "foreign_key_check", StringComparison.OrdinalIgnoreCase),
            "pragmas" => !command.InTransaction &&
                command.Text.Contains(
                    "foreign_keys", StringComparison.OrdinalIgnoreCase),
            _ => false
        }).ToList();

        Assert.NotEmpty(selected);
        Assert.All(selected, command =>
            Assert.True(
                command.Timeout == 1,
                $"{phase}: timeout={command.Timeout}; SQL={command.Text}"));
    }

    private sealed record Observation(
        string Text, int Timeout, bool InTransaction);

    private sealed class ProbedProvider : ISqlProvider, IMigrationPlanner
    {
        private readonly SqliteProvider _inner =
            new(TimeSpan.FromSeconds(30));

        public List<Observation> Seen { get; } = [];

        public string Id => _inner.Id;

        public CapabilitySet Capabilities => _inner.Capabilities;

        public IMigrationPlanner Planner => this;

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(
            DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            _inner.StampActorAsync(connection, actor, ct);

        public ValueTask<ProviderTransaction> BeginTransactionAsync(
            DbConnection connection, DbDataSource source,
            CancellationToken ct = default) =>
            _inner.BeginTransactionAsync(connection, source, ct);

        public ValueTask<ProviderTransaction> BeginMigrationUnitAsync(
            DbConnection connection, DbDataSource source,
            MigrationOptions options, CancellationToken ct = default) =>
            _inner.BeginMigrationUnitAsync(connection, source, options, ct);

        public void Validate(IReadOnlyList<Node> operations) =>
            _inner.Planner.Validate(operations);

        public MigrationRunPlan PlanRun(ISqlProvider provider) =>
            _inner.Planner.PlanRun(provider);

        public ValueTask<IMigrationUnit> BeginUnitAsync(
            DbConnection connection, IReadOnlyList<Node> operations,
            CancellationToken ct) =>
            _inner.Planner.BeginUnitAsync(
                new ObservedConnection(connection, Seen), operations, ct);
    }

    // Non-owning view: the runner retains ownership of the real connection.
    private sealed class ObservedConnection(
        DbConnection inner, List<Observation> seen) : DbConnection
    {
        [AllowNull]
        public override string ConnectionString
        {
            get => inner.ConnectionString;
            set => inner.ConnectionString = value;
        }

        public override string Database => inner.Database;
        public override string DataSource => inner.DataSource;
        public override string ServerVersion => inner.ServerVersion;
        public override ConnectionState State => inner.State;

        public override void Open() => inner.Open();
        public override void Close() => inner.Close();

        public override void ChangeDatabase(string databaseName) =>
            inner.ChangeDatabase(databaseName);

        protected override DbTransaction BeginDbTransaction(
            IsolationLevel isolationLevel) =>
            inner.BeginTransaction(isolationLevel);

        protected override DbCommand CreateDbCommand() =>
            new ObservedCommand(inner.CreateCommand(), seen);
    }

    private sealed class ObservedCommand(
        DbCommand inner, List<Observation> seen) : DbCommand
    {
        [AllowNull]
        public override string CommandText
        {
            get => inner.CommandText;
            set => inner.CommandText = value;
        }

        public override int CommandTimeout
        {
            get => inner.CommandTimeout;
            set => inner.CommandTimeout = value;
        }

        public override CommandType CommandType
        {
            get => inner.CommandType;
            set => inner.CommandType = value;
        }

        public override bool DesignTimeVisible
        {
            get => inner.DesignTimeVisible;
            set => inner.DesignTimeVisible = value;
        }

        public override UpdateRowSource UpdatedRowSource
        {
            get => inner.UpdatedRowSource;
            set => inner.UpdatedRowSource = value;
        }

        protected override DbConnection? DbConnection
        {
            get => inner.Connection;
            set => inner.Connection = value;
        }

        protected override DbTransaction? DbTransaction
        {
            get => inner.Transaction;
            set => inner.Transaction = value;
        }

        protected override DbParameterCollection DbParameterCollection =>
            inner.Parameters;

        protected override DbParameter CreateDbParameter() =>
            inner.CreateParameter();

        public override void Cancel() => inner.Cancel();
        public override void Prepare() => inner.Prepare();

        private void Record() =>
            seen.Add(new Observation(
                inner.CommandText,
                inner.CommandTimeout,
                inner.Transaction is not null));

        public override int ExecuteNonQuery()
        {
            Record();
            return inner.ExecuteNonQuery();
        }

        public override object? ExecuteScalar()
        {
            Record();
            return inner.ExecuteScalar();
        }

        protected override DbDataReader ExecuteDbDataReader(
            CommandBehavior behavior)
        {
            Record();
            return inner.ExecuteReader(behavior);
        }

        public override Task<int> ExecuteNonQueryAsync(
            CancellationToken cancellationToken)
        {
            Record();
            return inner.ExecuteNonQueryAsync(cancellationToken);
        }

        public override Task<object?> ExecuteScalarAsync(
            CancellationToken cancellationToken)
        {
            Record();
            return inner.ExecuteScalarAsync(cancellationToken);
        }

        protected override Task<DbDataReader> ExecuteDbDataReaderAsync(
            CommandBehavior behavior, CancellationToken cancellationToken)
        {
            Record();
            return inner.ExecuteReaderAsync(behavior, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }

        public override ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
