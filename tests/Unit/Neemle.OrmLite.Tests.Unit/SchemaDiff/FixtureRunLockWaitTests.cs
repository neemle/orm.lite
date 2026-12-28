using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SchemaDiff;

public sealed class FixtureRunLockWaitTests
{
    private static EntityDescriptor Notes(bool added)
    {
        var notes = EntityDescriptor.Of("Note", "notes", true).Property("Id", "id", ColumnType.Text, false, true);
        if (added) notes.Property("Body", "body", ColumnType.Text, true, false);
        return notes;
    }

    [Fact(DisplayName = "a schema diff apply takes the run lock by the planner's short-transaction wait")]
    public async Task An_apply_waits_for_the_run_lock_in_short_transactions()
    {
        var model = OrmSchema.Of("unit_run_lock", Notes(added: true));
        var database = new ScriptedSchemaProvider();
        database.Tables.Add(Notes(added: false));
        database.Model.AddRange(model.Entities);
        database.Applied.AddRange(model.Contributions().Select(c => c.Version));
        var source = database.Source();
        var planner = new LockingPlanner(database.Planner);
        await using var db = new OrmContext(source, new LockingProvider(database, planner));

        await DevelopmentSchemaSync.ApplyAsync(db, model);

        Assert.Equal(Assert.Single(planner.RunLockWait).Text, source.Executed[0]);
        Assert.StartsWith("do $$", source.Executed[0], StringComparison.Ordinal);
        Assert.DoesNotContain(source.Executed,
            sql => sql.StartsWith("SELECT pg_advisory_lock", StringComparison.Ordinal));
        Assert.Contains("pg_advisory_unlock(727274)", source.Executed[^1], StringComparison.Ordinal);
    }

    private sealed class LockingPlanner(IMigrationPlanner units) : IRunLockPlanner
    {
        private readonly PostgresMigrationPlanner _postgres = new(PostgresProvider.Instance);

        public IReadOnlyList<Statement> RunLockWait => _postgres.RunLockWait;

        public void Validate(IReadOnlyList<Node> operations) => units.Validate(operations);

        public MigrationRunPlan PlanRun(ISqlProvider provider) => _postgres.PlanRun(PostgresProvider.Instance);

        public ValueTask<IMigrationUnit> BeginUnitAsync(DbConnection connection, IReadOnlyList<Node> operations,
            CancellationToken ct) => units.BeginUnitAsync(connection, operations, ct);
    }

    private sealed class LockingProvider(ScriptedSchemaProvider database, IMigrationPlanner planner)
        : ISqlProvider, ISchemaDiffProvider
    {
        public string Id => database.Id;

        public CapabilitySet Capabilities => database.Capabilities;

        public IMigrationPlanner? Planner => planner;

        public string? DefaultNamespace => database.DefaultNamespace;

        public ISerializer CreateSerializer() => database.CreateSerializer();

        public Node Lower(Node tree) => database.Lower(tree);

        public Task<SchemaDiffObservation> InspectAsync(DbConnection connection, SchemaDiffInspection request,
            CancellationToken ct) => database.InspectAsync(connection, request, ct);

        public Task<ISchemaDiffApplySession> BeginDiffApplyAsync(DbConnection connection,
            SchemaDiffInspection request, CancellationToken ct) =>
            database.BeginDiffApplyAsync(connection, request, ct);
    }
}
