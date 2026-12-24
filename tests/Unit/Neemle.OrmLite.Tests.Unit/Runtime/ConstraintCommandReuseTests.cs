using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class ConstraintCommandReuseTests
{
    private static readonly Guid Owner = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Owned = new("22222222-2222-2222-2222-222222222222");

    private static readonly EntityDescriptor Parents = EntityDescriptor.Of(nameof(ReuseParent), "reuse_parents", true)
        .Property(nameof(ReuseParent.Id), "id", ColumnType.Uuid, false, true);

    private static readonly EntityDescriptor Children = EntityDescriptor.Of(nameof(ReuseChild), "reuse_children", true)
        .Property(nameof(ReuseChild.Id), "id", ColumnType.Uuid, false, true)
        .Property(nameof(ReuseChild.ParentId), "parent_id", ColumnType.Uuid, true, false)
        .ForeignKey(new("fk_reuse_child_parent", "parent_id", new("reuse_parents", "id"), ReferentialAction.Restrict));

    static ConstraintCommandReuseTests()
    {
        OrmMeta.Register<ReuseParent>(Parents);
        OrmMeta.Register<ReuseChild>(Children);
        OrphanModel.RegisterCollection(
            new OrphanEntityBinding<ReuseParent, Guid>(Parents, static row => [row.Id], static row => row.Id),
            new OrphanEntityBinding<ReuseChild, Guid>(Children, static row => [row.Id, row.ParentId], static row => row.Id),
            new("Children", nameof(ReuseChild.ParentId)));
    }

    [Fact(DisplayName = "ORML-348 a command handed out again is not read by the provider of its earlier use")]
    public void A_bind_without_a_classifier_clears_the_earlier_binding()
    {
        var violations = typeof(OrmContext).Assembly.GetType("Neemle.OrmLite.ConstraintViolations", throwOnError: true)!;
        const System.Reflection.BindingFlags Internal = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var bind = violations.GetMethod("BindClassifier", Internal, [typeof(System.Data.Common.DbCommand), typeof(ISqlProvider)])!;
        var bound = violations.GetMethod("BoundTo", Internal)!;
        using var source = new FaultingDataSource(new DriverFault("unused"));
        using var connection = source.CreateConnection();
        using var command = connection.CreateCommand();

        bind.Invoke(null, [command, PostgresProvider.Instance]);
        Assert.Same(PostgresProvider.Instance, bound.Invoke(null, [command]));
        bind.Invoke(null, [command, null]);

        Assert.Null(bound.Invoke(null, [command]));
    }

    [Fact(DisplayName = "ORML-348 a named lock on a command handed out again is read by the provider of its own statement")]
    public async Task A_named_lock_rebinds_a_reused_command()
    {
        var source = new ReusingDataSource();
        ConstraintViolations.BindClassifier(source.Command, new NamedProvider("earlier"));
        await using var db = new OrmContext(source, new NamedProvider("current"));
        await using var unit = await UnitOfWork.BeginAsync(db);

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() => unit.LockAsync("k"));

        Assert.Equal("current", error.ConstraintName);
    }

    [Fact(DisplayName = "ORML-348 an orphan write on a command handed out again is read by the provider of its own statement")]
    public async Task An_orphan_write_rebinds_a_reused_command()
    {
        var source = new ReusingDataSource();
        ConstraintViolations.BindClassifier(source.Command, new NamedProvider("earlier"));
        await using var db = new OrmContext(source, new NamedProvider("current"));
        await using var replacement = await OrphanCollections.BeginAsync(db,
            OrphanCollections.Relation<ReuseParent, ReuseChild, Guid, Guid>("Children"), Owner,
            new OrphanOptions(new(5, 5, 5, 5, 50), OrphanMode.Delete));

        var failure = await Assert.ThrowsAsync<OrphanException>(
            () => replacement.ApplyAsync(new([], OrphanPresentWrites<ReuseChild>.None)));

        var violation = Assert.IsType<ConstraintViolationException>(failure.InnerException);
        Assert.Equal("current", violation.ConstraintName);
    }

    private sealed class ReuseParent
    {
        public Guid Id { get; set; }
    }

    private sealed class ReuseChild
    {
        public Guid Id { get; set; }

        public Guid? ParentId { get; set; }
    }

    private sealed class NamedProvider(string name) : ISqlProvider, IOrphanSnapshotGuard, IOrphanGuardLease
    {
        public string Id => name;

        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities;

        public IReadOnlyList<object> OriginalKeys { get; } = [Owned];

        public int StatementsUsed => 0;

        public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();

        public Node Lower(Node tree) => PostgresProvider.Instance.Lower(tree);

        public ConstraintViolationException? ClassifyConstraintViolation(DbException error) =>
            new(ConstraintViolationKind.Check, error, name);

        public Task<IOrphanGuardLease> AcquireAsync(DbConnection connection, DbTransaction transaction,
            OrphanGuardRequest request, CancellationToken ct) => Task.FromResult<IOrphanGuardLease>(this);

        public Task VerifyEffectsAsync(OrphanMode mode, CancellationToken ct) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class ReusingDataSource : DbDataSource
    {
        private readonly FaultingDataSource _faulting = new(new DriverFault("check"));

        public ReusingDataSource() => Command = _faulting.CreateConnection().CreateCommand();

        public DbCommand Command { get; }

        public override string ConnectionString => "reusing";

        protected override DbConnection CreateDbConnection() => new ReusingConnection(Command);
    }

    private sealed class ReusingConnection(DbCommand command) : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;

        [AllowNull]
        public override string ConnectionString { get; set; } = "reusing";

        public override string Database => "reusing";

        public override string DataSource => "reusing";

        public override string ServerVersion => "1";

        public override ConnectionState State => _state;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close() => _state = ConnectionState.Closed;

        public override void Open() => _state = ConnectionState.Open;

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
            new FaultingTransaction(this, isolationLevel);

        protected override DbCommand CreateDbCommand()
        {
            command.Connection = this;
            return command;
        }
    }
}
