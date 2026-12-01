// §803 FULL proposal (ORML-292, FULL, round 1); placed unchanged except that the one late-reader test, which the item
// refused (a data-modifying RETURNING statement finishes on the server before its first row is sent), and the reader
// plumbing only that test used are left out.
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class ConstraintViolationAttackTests
{
    private const string RowMarker = "synthetic-row-marker";

    public ConstraintViolationAttackTests() => UnitRow.Register();

    [Theory]
    [InlineData("nonquery")]
    [InlineData("scalar")]
    [InlineData("reader")]
    public async Task L2_Synchronous_driver_throw_is_classified(string operation)
    {
        var driver = new DriverFault("23505", "duplicate value: " + RowMarker);
        await using var source = new AttackSource(driver);
        await using var db = new OrmContext(source, new TestProvider());

        var violation = await Assert.ThrowsAsync<ConstraintViolationException>(
            async () =>
            {
                var rows = new Query<UnitRow>(db, UnitRow.Map)
                    .Where(r => r.Name == "before");

                switch (operation)
                {
                    case "nonquery":
                        await rows.DeleteAsync();
                        break;
                    case "scalar":
                        await OrmExec.InsertEntityAsync(
                            db, Shapes.Counter(), new Counter(),
                            static e => [e.Id, "name"],
                            static (e, id) => e.Id = id);
                        break;
                    default:
                        await rows.DeleteReturningAsync([r => r.Id]);
                        break;
                }
            });

        Assert.Same(driver, violation.InnerException);
        Assert.DoesNotContain(RowMarker, violation.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void L3_Public_field_reconstruction_preserves_equality()
    {
        var compiled = Compile(new TestProvider(), StatementKind.Write);
        var reconstructed = new Statement(
            compiled.Text, compiled.Parameters, compiled.Kind);

        Assert.True(compiled.Equals(reconstructed));
    }

    [Fact]
    public void L3_Public_field_reconstruction_hits_existing_statement_cache()
    {
        var compiled = Compile(new TestProvider(), StatementKind.Write);
        var cachedPlan = new object();
        var cache = new Dictionary<Statement, object>
        {
            [compiled] = cachedPlan,
        };

        var lookup = new Statement(
            compiled.Text, compiled.Parameters, compiled.Kind);

        Assert.True(cache.TryGetValue(lookup, out var found),
            "Reconstructing the public key must not require rebuilding the plan.");
        Assert.Same(cachedPlan, found);
    }

    [Fact]
    public void F4_Retained_read_statement_does_not_retain_its_provider()
    {
        var (statement, provider) = CompileReadWithWeakProvider();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var retained = provider.IsAlive;
        GC.KeepAlive(statement);

        Assert.False(retained,
            "A read statement retains a provider it never uses for classification.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Statement Statement, WeakReference Provider)
        CompileReadWithWeakProvider()
    {
        var provider = new TestProvider();
        return (Compile(provider, StatementKind.Read), new WeakReference(provider));
    }

    private static Statement Compile(ISqlProvider provider, StatementKind kind) =>
        StatementCompiler.Compile(new Select([new Param(0, 1)]), provider, kind);

    private sealed class Counter
    {
        public long Id { get; set; }
    }

    private sealed class TestProvider : ISqlProvider
    {
        public string Id => "attack-double";
        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities;
        public ISerializer CreateSerializer() =>
            PostgresProvider.Instance.CreateSerializer();
        public Node Lower(Node tree) => PostgresProvider.Instance.Lower(tree);

        public ConstraintViolationException? ClassifyConstraintViolation(
            DbException error) =>
            error is DriverFault { Code: "23505" }
                ? new ConstraintViolationException(
                    ConstraintViolationKind.Unique, error,
                    "uq_probe", "unit_rows", "name")
                : null;
    }

    private sealed class AttackSource(DbException failure) : DbDataSource
    {
        public override string ConnectionString => "attack-double";

        protected override DbConnection CreateDbConnection() =>
            new AttackConnection(failure);

        protected override DbCommand CreateDbCommand(string? commandText = null) =>
            new AttackCommand(failure) { CommandText = commandText ?? "" };
    }

    private sealed class AttackConnection(DbException failure) : DbConnection
    {
        private ConnectionState _state;

        [AllowNull]
        public override string ConnectionString { get; set; } = "attack-double";
        public override string Database => "double";
        public override string DataSource => "double";
        public override string ServerVersion => "1";
        public override ConnectionState State => _state;

        public override void Open() => _state = ConnectionState.Open;
        public override void Close() => _state = ConnectionState.Closed;
        public override void ChangeDatabase(string databaseName) =>
            throw new NotSupportedException();

        protected override DbTransaction BeginDbTransaction(IsolationLevel level) =>
            throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() =>
            new AttackCommand(failure) { Connection = this };
    }

    private sealed class AttackCommand(DbException failure) : DbCommand
    {
        private readonly FakeParameterCollection _parameters = new();

        [AllowNull]
        public override string CommandText { get; set; } = "";
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; } = CommandType.Text;
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; }
        protected override DbTransaction? DbTransaction { get; set; }
        protected override DbParameterCollection DbParameterCollection => _parameters;
        protected override DbParameter CreateDbParameter() => new FakeParameter();

        public override void Cancel() { }
        public override void Prepare() { }
        public override int ExecuteNonQuery() => throw failure;
        public override object? ExecuteScalar() => throw failure;

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
            throw failure;

        // Deliberately throw before returning a Task, as permitted by an override.
        public override Task<int> ExecuteNonQueryAsync(CancellationToken ct) =>
            throw failure;

        public override Task<object?> ExecuteScalarAsync(CancellationToken ct) =>
            throw failure;

        protected override Task<DbDataReader> ExecuteDbDataReaderAsync(
            CommandBehavior behavior, CancellationToken ct) =>
            throw failure;
    }
}
