using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

internal sealed class OnlineProvider(OnlineDriver driver) : ISqlProvider
{
    private readonly ISqlProvider _inner = Postgres.PostgresProvider.Instance;

    public IReadOnlyList<Statement> Build { get; set; } =
        [new("ONLINE BUILD 1", [], StatementKind.Ddl), new("ONLINE BUILD 2", [], StatementKind.Ddl)];

    public Exception? VerifyFailure { get; set; }

    public bool Exclusive { get; set; } = true;

    public string Id => _inner.Id;

    public CapabilitySet Capabilities { get; set; } = Postgres.PostgresProvider.Instance.Capabilities;

    public IMigrationPlanner? Planner => new Port(this, driver);

    public ISerializer CreateSerializer() => _inner.CreateSerializer();

    public Node Lower(Node tree) => _inner.Lower(tree);

    private sealed class Port(OnlineProvider owner, OnlineDriver driver) : IOnlineMigrationPlanner
    {
        public void Validate(IReadOnlyList<Node> operations) => new StatementPlanner(owner).Validate(operations);

        public MigrationRunPlan PlanRun(ISqlProvider provider) =>
            owner.Exclusive
                ? Postgres.PostgresProvider.Instance.Planner!.PlanRun(provider)
                : MigrationRunPlan.LockFree(provider);

        public ValueTask<IMigrationUnit> BeginUnitAsync(
            DbConnection connection, IReadOnlyList<Node> operations, CancellationToken ct) =>
            new StatementPlanner(owner).BeginUnitAsync(connection, operations, ct);

        public bool IsOnline(Node operation) => operation is CreateIndex;

        public Task<OnlinePlan> PlanOnlineAsync(
            DbConnection connection, Node operation, string? version, CancellationToken ct)
        {
            driver.Lines.Add($"PLAN {version ?? "-"}");
            return Task.FromResult(new OnlinePlan(owner.Build));
        }

        public Task VerifyOnlineAsync(DbConnection connection, Node operation, CancellationToken ct)
        {
            driver.Lines.Add("VERIFY");
            return owner.VerifyFailure is { } failure ? Task.FromException(failure) : Task.CompletedTask;
        }
    }
}
